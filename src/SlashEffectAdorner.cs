using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DesktopMemo
{
    public static class SlashEffectAdorner
    {
        public static void PlaySlashAndCollapse(FrameworkElement card, Color accentColor, bool enabled, Action onComplete)
        {
            if (onComplete == null) return;
            if (!enabled || card == null || PresentationSource.FromVisual(card) == null || card.ActualWidth <= 4 || card.ActualHeight <= 4)
            {
                onComplete();
                return;
            }

            AdornerLayer layer = AdornerLayer.GetAdornerLayer(card);
            if (layer == null)
            {
                onComplete();
                return;
            }

            bool finished = false;
            Action fireOnce = delegate
            {
                if (finished) return;
                finished = true;
                onComplete();
            };

            card.IsHitTestVisible = false;
            double startH = card.ActualHeight;
            card.MaxHeight = startH;

            // Simultaneous soft fade + height collapse
            var ease = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4.5 };
            ease.Freeze();
            var opAnim = new DoubleAnimation(1.0, 0.0, new Duration(TimeSpan.FromMilliseconds(160))) { EasingFunction = ease };
            var hAnim = new DoubleAnimation(startH, 0.0, new Duration(TimeSpan.FromMilliseconds(220))) { EasingFunction = ease };
            Timeline.SetDesiredFrameRate(opAnim, SpringAnimationHelper.TargetFrameRate);
            Timeline.SetDesiredFrameRate(hAnim, SpringAnimationHelper.TargetFrameRate);
            card.BeginAnimation(UIElement.OpacityProperty, opAnim);
            card.BeginAnimation(FrameworkElement.MaxHeightProperty, hAnim);

            var adorner = new SlashOverlayAdorner(card, layer, accentColor, fireOnce);
            layer.Add(adorner);
            adorner.Start();
        }

        private class MistParticle
        {
            public double StartX;
            public double StartY;
            public double Vx;
            public double Vy;
            public double Radius;
            public double DelayMs;
        }

        private class SlashOverlayAdorner : Adorner
        {
            private readonly AdornerLayer _layer;
            private readonly Color _accent;
            private readonly Action _onDone;
            private readonly Stopwatch _sw = new Stopwatch();
            private readonly MistParticle[] _particles;
            private readonly double _w;
            private readonly double _h;
            private bool _stopped = false;
            private const double TotalMs = 230.0;

            public SlashOverlayAdorner(FrameworkElement adorned, AdornerLayer layer, Color accent, Action onDone)
                : base(adorned)
            {
                _layer = layer;
                _accent = accent;
                _onDone = onDone;
                IsHitTestVisible = false;
                _w = Math.Max(20.0, adorned.ActualWidth);
                _h = Math.Max(20.0, adorned.ActualHeight);

                var rng = new Random(unchecked((int)DateTime.UtcNow.Ticks ^ adorned.GetHashCode()));
                _particles = new MistParticle[16];
                for (int i = 0; i < _particles.Length; i++)
                {
                    double t = 0.08 + (0.84 * i / (_particles.Length - 1));
                    double px = 6.0 + (_w - 12.0) * t;
                    double py = 6.0 + (_h - 12.0) * t;
                    _particles[i] = new MistParticle
                    {
                        StartX = px + (rng.NextDouble() - 0.5) * 8.0,
                        StartY = py + (rng.NextDouble() - 0.5) * 8.0,
                        Vx = (rng.NextDouble() - 0.5) * 46.0,
                        Vy = -14.0 - rng.NextDouble() * 34.0,
                        Radius = 1.6 + rng.NextDouble() * 2.4,
                        DelayMs = 20.0 + t * 75.0
                    };
                }

                adorned.Unloaded += OnTargetUnloaded;
            }

            public void Start()
            {
                _sw.Start();
                CompositionTarget.Rendering += OnRendering;
            }

            private void OnTargetUnloaded(object sender, RoutedEventArgs e)
            {
                StopAndComplete();
            }

            private void OnRendering(object sender, EventArgs e)
            {
                if (_stopped) return;
                if (_sw.Elapsed.TotalMilliseconds >= TotalMs)
                {
                    StopAndComplete();
                    return;
                }
                InvalidateVisual();
            }

            private void StopAndComplete()
            {
                if (_stopped) return;
                _stopped = true;
                _sw.Stop();
                CompositionTarget.Rendering -= OnRendering;
                FrameworkElement fe = AdornedElement as FrameworkElement;
                if (fe != null) fe.Unloaded -= OnTargetUnloaded;
                try { _layer.Remove(this); } catch { }
                if (_onDone != null) _onDone();
            }

            protected override void OnRender(DrawingContext dc)
            {
                double elapsed = _sw.Elapsed.TotalMilliseconds;

                // 1. Diagonal razor-glint line (0..125ms)
                if (elapsed <= 145.0)
                {
                    double prog = Math.Max(0.0, Math.Min(1.0, elapsed / 100.0));
                    double fade = elapsed <= 90.0 ? 1.0 : Math.Max(0.0, 1.0 - ((elapsed - 90.0) / 55.0));
                    double sx = 6.0;
                    double sy = 6.0;
                    double ex = sx + (_w - 12.0) * prog;
                    double ey = sy + (_h - 12.0) * prog;

                    var glowColor = Color.FromArgb((byte)(155 * fade), _accent.R, _accent.G, _accent.B);
                    var coreColor = Color.FromArgb((byte)(245 * fade), 255, 255, 255);
                    var glowPen = new Pen(new SolidColorBrush(glowColor), 5.0) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                    var corePen = new Pen(new SolidColorBrush(coreColor), 1.9) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                    dc.DrawLine(glowPen, new Point(sx, sy), new Point(ex, ey));
                    dc.DrawLine(corePen, new Point(sx, sy), new Point(ex, ey));
                }

                // 2. Fine mist particles drifting gently outward
                for (int i = 0; i < _particles.Length; i++)
                {
                    MistParticle p = _particles[i];
                    double pt = elapsed - p.DelayMs;
                    if (pt <= 0.0) continue;
                    double norm = Math.Min(1.0, pt / 145.0);
                    double alpha = (1.0 - norm) * (1.0 - norm);
                    if (alpha <= 0.02) continue;

                    double cx = p.StartX + p.Vx * norm;
                    double cy = p.StartY + p.Vy * norm;
                    double r = p.Radius * (1.0 - norm * 0.35);
                    Color pc = i % 3 == 0
                        ? Color.FromArgb((byte)(220 * alpha), 255, 255, 255)
                        : Color.FromArgb((byte)(190 * alpha), _accent.R, _accent.G, _accent.B);
                    dc.DrawEllipse(new SolidColorBrush(pc), null, new Point(cx, cy), r, r);
                }
            }
        }
    }
}
