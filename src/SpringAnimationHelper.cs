using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DesktopMemo
{
    public class IosSpringEase : EasingFunctionBase
    {
        public static readonly DependencyProperty DampingProperty =
            DependencyProperty.Register("Damping", typeof(double), typeof(IosSpringEase), new PropertyMetadata(0.76));

        public static readonly DependencyProperty StiffnessProperty =
            DependencyProperty.Register("Stiffness", typeof(double), typeof(IosSpringEase), new PropertyMetadata(14.0));

        public double Damping
        {
            get { return (double)GetValue(DampingProperty); }
            set { SetValue(DampingProperty, value); }
        }

        public double Stiffness
        {
            get { return (double)GetValue(StiffnessProperty); }
            set { SetValue(StiffnessProperty, value); }
        }

        public IosSpringEase()
        {
            EasingMode = EasingMode.EaseOut;
        }

        protected override Freezable CreateInstanceCore()
        {
            return new IosSpringEase();
        }

        protected override double EaseInCore(double normalizedTime)
        {
            // Since EasingMode defaults to EaseOut in constructor, WPF calls EaseInCore(1 - t) for EaseOut.
            // To guarantee clean monotonic damped overshoot with Ease(0)=0 and Ease(1)=1:
            if (normalizedTime <= 0.0) return 0.0;
            if (normalizedTime >= 1.0) return 1.0;

            double t = normalizedTime;
            double decay = Math.Exp(-8.5 * t);
            double wave = Math.Cos(10.5 * t);
            double val = 1.0 - decay * wave;
            // Smoothly clamp endpoint blend at t -> 1
            double blend = t * t * t;
            return val * (1.0 - blend) + 1.0 * blend;
        }
    }

    public static class SpringAnimationHelper
    {
        private static bool _highRefreshInitialized = false;
        private static int _targetFrameRate = 60;
        private static int _revealGeneration = 0;
        private static System.Windows.Threading.DispatcherTimer _pendingRevealTimer;
        private static readonly CubicEase _sharedCubicIn;
        private static readonly CubicEase _sharedCubicOut;
        private static readonly ExponentialEase _sharedBloomOut;
        private static readonly ExponentialEase _sharedFluidOut;
        private static readonly ExponentialEase _sharedSnapOut;
        private static readonly CubicEase _sharedRevealEase;
        private static readonly BackEase _sharedSpringOut;

        static SpringAnimationHelper()
        {
            _sharedCubicIn = new CubicEase { EasingMode = EasingMode.EaseIn };
            _sharedCubicIn.Freeze();

            _sharedCubicOut = new CubicEase { EasingMode = EasingMode.EaseOut };
            _sharedCubicOut.Freeze();

            _sharedBloomOut = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 3.6 };
            _sharedBloomOut.Freeze();

            _sharedFluidOut = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 5.2 };
            _sharedFluidOut.Freeze();

            _sharedSnapOut = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 6.2 };
            _sharedSnapOut.Freeze();

            _sharedRevealEase = new CubicEase { EasingMode = EasingMode.EaseInOut };
            _sharedRevealEase.Freeze();

            _sharedSpringOut = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.24 };
            _sharedSpringOut.Freeze();
        }

        public static int TargetFrameRate
        {
            get { return _targetFrameRate; }
        }

        public static void InitializeHighRefreshRate()
        {
            if (_highRefreshInitialized) return;
            _highRefreshInitialized = true;
            try
            {
                _targetFrameRate = Win32Native.GetMaxMonitorRefreshRate();
                Timeline.DesiredFrameRateProperty.OverrideMetadata(
                    typeof(Timeline),
                    new FrameworkPropertyMetadata { DefaultValue = _targetFrameRate });
            }
            catch
            {
                if (_targetFrameRate < 60) _targetFrameRate = 60;
            }
        }

        public static IEasingFunction CreateSmoothSpring(double damping)
        {
            return _sharedCubicOut;
        }

        public static IEasingFunction CreateIosSpring()
        {
            return _sharedSpringOut;
        }

        public static IEasingFunction CreateIosFluid()
        {
            return _sharedFluidOut;
        }

        public static void AttachSpringPress(FrameworkElement elem)
        {
            if (elem == null) return;
            elem.RenderTransformOrigin = new Point(0.5, 0.5);
            ScaleTransform scale = elem.RenderTransform as ScaleTransform;
            if (scale == null)
            {
                scale = new ScaleTransform(1.0, 1.0);
                elem.RenderTransform = scale;
            }

            bool isPressed = false;
            elem.PreviewMouseLeftButtonDown += delegate
            {
                isPressed = true;
                AnimateScale(scale, 0.972, 40, _sharedSnapOut);
            };
            elem.PreviewMouseLeftButtonUp += delegate
            {
                if (!isPressed) return;
                isPressed = false;
                AnimateScale(scale, 1.0, 120, _sharedSnapOut);
            };
            elem.MouseLeave += delegate
            {
                if (!isPressed) return;
                isPressed = false;
                AnimateScale(scale, 1.0, 100, _sharedSnapOut);
            };
        }

        public static void AnimateScale(ScaleTransform scale, double target, int durationMs, IEasingFunction ease)
        {
            if (scale == null) return;
            var dur = new Duration(TimeSpan.FromMilliseconds(durationMs));
            var ax = new DoubleAnimation(target, dur) { EasingFunction = ease ?? _sharedFluidOut };
            var ay = new DoubleAnimation(target, dur) { EasingFunction = ease ?? _sharedFluidOut };
            Timeline.SetDesiredFrameRate(ax, _targetFrameRate);
            Timeline.SetDesiredFrameRate(ay, _targetFrameRate);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, ax);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, ay);
        }

        private static void EnsureSlidePillTransforms(FrameworkElement pill, out ScaleTransform sc, out TranslateTransform tt)
        {
            const double baseWidth = 100.0;
            if (double.IsNaN(pill.Width) || Math.Abs(pill.Width - baseWidth) > 0.1)
            {
                pill.BeginAnimation(FrameworkElement.WidthProperty, null);
                pill.Width = baseWidth;
            }
            pill.RenderTransformOrigin = new Point(0.0, 0.5);
            TransformGroup tg = pill.RenderTransform as TransformGroup;
            if (tg != null && tg.Children.Count == 2 && tg.Children[0] is ScaleTransform && tg.Children[1] is TranslateTransform)
            {
                sc = (ScaleTransform)tg.Children[0];
                tt = (TranslateTransform)tg.Children[1];
                return;
            }
            sc = new ScaleTransform(1.0, 1.0);
            tt = new TranslateTransform(0.0, 0.0);
            tg = new TransformGroup();
            tg.Children.Add(sc);
            tg.Children.Add(tt);
            pill.RenderTransform = tg;
        }

        public static void SetSlideIndicatorImmediate(FrameworkElement pill, double targetX, double targetWidth)
        {
            if (pill == null) return;
            double safeScaleX = Math.Max(10.0, targetWidth) / 100.0;
            ScaleTransform sc;
            TranslateTransform tt;
            EnsureSlidePillTransforms(pill, out sc, out tt);
            sc.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            tt.BeginAnimation(TranslateTransform.XProperty, null);
            sc.ScaleX = safeScaleX;
            tt.X = targetX;
        }

        public static void AnimateSlideIndicator(FrameworkElement pill, double targetX, double targetWidth, int durationMs)
        {
            if (pill == null) return;
            double safeScaleX = Math.Max(10.0, targetWidth) / 100.0;
            bool firstAttach = !(pill.RenderTransform is TransformGroup);
            ScaleTransform sc;
            TranslateTransform tt;
            EnsureSlidePillTransforms(pill, out sc, out tt);
            if (firstAttach)
            {
                sc.ScaleX = safeScaleX;
                tt.X = targetX;
                return;
            }

            int totalMs = Math.Max(130, durationMs);
            var dur = new Duration(TimeSpan.FromMilliseconds(totalMs));

            var animX = new DoubleAnimation(targetX, dur) { EasingFunction = _sharedSpringOut };
            var animSx = new DoubleAnimation(safeScaleX, dur) { EasingFunction = _sharedSpringOut };
            Timeline.SetDesiredFrameRate(animX, _targetFrameRate);
            Timeline.SetDesiredFrameRate(animSx, _targetFrameRate);
            tt.BeginAnimation(TranslateTransform.XProperty, animX);
            sc.BeginAnimation(ScaleTransform.ScaleXProperty, animSx);
        }

        public static void AnimateViewTransition(UIElement view, double fromOffsetY, int durationMs)
        {
            if (view == null) return;
            TranslateTransform trans = view.RenderTransform as TranslateTransform;
            if (trans == null)
            {
                trans = new TranslateTransform(0, 0);
                view.RenderTransform = trans;
            }

            double startY = Math.Abs(fromOffsetY) < 0.1 ? 6.0 : (Math.Sign(fromOffsetY) * 6.0);
            int safeMs = Math.Max(90, Math.Min(160, durationMs > 0 ? durationMs : 125));
            var yAnim = new DoubleAnimation(startY, 0.0, new Duration(TimeSpan.FromMilliseconds(safeMs)))
            {
                EasingFunction = _sharedSnapOut
            };
            Timeline.SetDesiredFrameRate(yAnim, _targetFrameRate);

            view.BeginAnimation(UIElement.OpacityProperty, null);
            view.Opacity = 1.0;
            trans.BeginAnimation(TranslateTransform.XProperty, null);
            trans.X = 0.0;
            trans.BeginAnimation(TranslateTransform.YProperty, yAnim);
        }

        public static void AnimateVerticalIndicator(FrameworkElement indicator, double targetY, int durationMs)
        {
            if (indicator == null) return;
            TranslateTransform tt = indicator.RenderTransform as TranslateTransform;
            if (tt == null)
            {
                tt = new TranslateTransform(0.0, targetY);
                indicator.RenderTransform = tt;
                return;
            }
            int safeMs = Math.Max(100, durationMs > 0 ? durationMs : 165);
            var animY = new DoubleAnimation(targetY, new Duration(TimeSpan.FromMilliseconds(safeMs)))
            {
                EasingFunction = _sharedSnapOut
            };
            Timeline.SetDesiredFrameRate(animY, _targetFrameRate);
            tt.BeginAnimation(TranslateTransform.YProperty, animY);
        }

        public static void AnimateIconSpin(FrameworkElement elem, double fromAngle, int durationMs)
        {
            if (elem == null) return;
            elem.RenderTransformOrigin = new Point(0.5, 0.5);
            RotateTransform rt = elem.RenderTransform as RotateTransform;
            if (rt == null)
            {
                rt = new RotateTransform(fromAngle);
                elem.RenderTransform = rt;
            }
            int safeMs = Math.Max(120, durationMs > 0 ? durationMs : 260);
            var spin = new DoubleAnimation(fromAngle, 0.0, new Duration(TimeSpan.FromMilliseconds(safeMs)))
            {
                EasingFunction = _sharedSnapOut
            };
            Timeline.SetDesiredFrameRate(spin, _targetFrameRate);
            rt.BeginAnimation(RotateTransform.AngleProperty, spin);
        }

        public static void AnimateCircularThemeReveal(
            FrameworkElement captureTarget,
            System.Windows.Controls.Panel overlayHost,
            Point originInTarget,
            Action applyNewThemeAction,
            int durationMs)
        {
            AnimateCircularThemeReveal(
                captureTarget,
                overlayHost,
                originInTarget,
                applyNewThemeAction,
                durationMs,
                Color.FromRgb(250, 249, 245),
                Color.FromRgb(201, 100, 66));
        }

        public static void AnimateCircularThemeReveal(
            FrameworkElement captureTarget,
            System.Windows.Controls.Panel overlayHost,
            Point originInTarget,
            Action applyNewThemeAction,
            int durationMs,
            Color waveFillColor)
        {
            AnimateCircularThemeReveal(
                captureTarget,
                overlayHost,
                originInTarget,
                applyNewThemeAction,
                durationMs,
                waveFillColor,
                Color.FromRgb(201, 100, 66));
        }

        public static void AnimateCircularThemeReveal(
            FrameworkElement captureTarget,
            System.Windows.Controls.Panel overlayHost,
            Point originInTarget,
            Action applyNewThemeAction,
            int durationMs,
            Color waveFillColor,
            Color waveRimColor)
        {
            // Continuous soft luminous radial bloom + mid-sweep crossfade:
            //   - Frame 0: soft feathered RadialGradientBrush expands continuously (zero click freeze, zero hard edge).
            //   - Mid-sweep (~80ms): swap theme smoothly underneath while the bloom glides outward, then dissolve both.
            // Zero RenderTargetBitmap / OpacityMask; 100% rapid-click safe via _revealGeneration.
            int gen = ++_revealGeneration;
            if (_pendingRevealTimer != null)
            {
                _pendingRevealTimer.Stop();
                _pendingRevealTimer = null;
            }
            if (overlayHost != null)
            {
                overlayHost.Children.Clear();
                overlayHost.Visibility = Visibility.Collapsed;
            }

            bool hasVisual = captureTarget != null && overlayHost != null;
            PresentationSource source = hasVisual ? PresentationSource.FromVisual(captureTarget) : null;
            double w = hasVisual ? captureTarget.ActualWidth : 0.0;
            double h = hasVisual ? captureTarget.ActualHeight : 0.0;
            if (!hasVisual || source == null || source.CompositionTarget == null || w <= 2 || h <= 2)
            {
                if (applyNewThemeAction != null) applyNewThemeAction();
                return;
            }

            bool swapped = false;
            try
            {
                double ox = originInTarget.X;
                double oy = originInTarget.Y;
                double d1 = Math.Sqrt(ox * ox + oy * oy);
                double d2 = Math.Sqrt((w - ox) * (w - ox) + oy * oy);
                double d3 = Math.Sqrt(ox * ox + (h - oy) * (h - oy));
                double d4 = Math.Sqrt((w - ox) * (w - ox) + (h - oy) * (h - oy));
                double maxR = Math.Max(Math.Max(d1, d2), Math.Max(d3, d4)) + 48.0;

                const double baseRadius = 32.0;
                double targetScale = Math.Max(2.2, (maxR / baseRadius) * 1.18);

                var radialBrush = new RadialGradientBrush
                {
                    GradientOrigin = new Point(0.5, 0.5),
                    Center = new Point(0.5, 0.5),
                    RadiusX = 0.5,
                    RadiusY = 0.5
                };
                radialBrush.GradientStops.Add(new GradientStop(Color.FromArgb(205, waveFillColor.R, waveFillColor.G, waveFillColor.B), 0.00));
                radialBrush.GradientStops.Add(new GradientStop(Color.FromArgb(165, waveFillColor.R, waveFillColor.G, waveFillColor.B), 0.52));
                radialBrush.GradientStops.Add(new GradientStop(Color.FromArgb(72, waveRimColor.R, waveRimColor.G, waveRimColor.B), 0.78));
                radialBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, waveFillColor.R, waveFillColor.G, waveFillColor.B), 1.00));
                radialBrush.Freeze();

                var scale = new ScaleTransform(0.2, 0.2);
                var wave = new System.Windows.Shapes.Ellipse
                {
                    Width = baseRadius * 2.0,
                    Height = baseRadius * 2.0,
                    Fill = radialBrush,
                    Opacity = 0.88,
                    IsHitTestVisible = false,
                    RenderTransformOrigin = new Point(0.5, 0.5),
                    RenderTransform = scale
                };

                var canvas = new System.Windows.Controls.Canvas
                {
                    IsHitTestVisible = false,
                    ClipToBounds = true
                };
                System.Windows.Controls.Canvas.SetLeft(wave, ox - baseRadius);
                System.Windows.Controls.Canvas.SetTop(wave, oy - baseRadius);
                canvas.Children.Add(wave);

                overlayHost.Children.Add(canvas);
                overlayHost.Visibility = Visibility.Visible;

                int totalMs = Math.Max(260, Math.Min(340, durationMs > 0 ? durationMs : 300));
                var expandDur = new Duration(TimeSpan.FromMilliseconds(totalMs));
                var sxAnim = new DoubleAnimation(0.2, targetScale, expandDur) { EasingFunction = _sharedBloomOut };
                var syAnim = new DoubleAnimation(0.2, targetScale, expandDur) { EasingFunction = _sharedBloomOut };
                Timeline.SetDesiredFrameRate(sxAnim, _targetFrameRate);
                Timeline.SetDesiredFrameRate(syAnim, _targetFrameRate);

                scale.BeginAnimation(ScaleTransform.ScaleXProperty, sxAnim);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, syAnim);

                var timer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(80)
                };
                _pendingRevealTimer = timer;
                timer.Tick += delegate
                {
                    if (swapped || gen != _revealGeneration)
                    {
                        timer.Stop();
                        return;
                    }
                    timer.Stop();
                    if (_pendingRevealTimer == timer) _pendingRevealTimer = null;
                    swapped = true;

                    try
                    {
                        if (applyNewThemeAction != null) applyNewThemeAction();
                    }
                    catch { }

                    var bodyFade = new DoubleAnimation(0.93, 1.0, new Duration(TimeSpan.FromMilliseconds(140)))
                    {
                        EasingFunction = _sharedCubicOut
                    };
                    Timeline.SetDesiredFrameRate(bodyFade, _targetFrameRate);
                    captureTarget.BeginAnimation(UIElement.OpacityProperty, bodyFade);

                    var waveFade = new DoubleAnimation(0.88, 0.0, new Duration(TimeSpan.FromMilliseconds(210)))
                    {
                        EasingFunction = _sharedCubicOut
                    };
                    Timeline.SetDesiredFrameRate(waveFade, _targetFrameRate);

                    bool cleaned = false;
                    waveFade.Completed += delegate
                    {
                        if (cleaned || gen != _revealGeneration) return;
                        cleaned = true;
                        overlayHost.Children.Clear();
                        overlayHost.Visibility = Visibility.Collapsed;
                    };
                    wave.BeginAnimation(UIElement.OpacityProperty, waveFade);
                };
                timer.Start();
            }
            catch
            {
                if (_pendingRevealTimer != null)
                {
                    _pendingRevealTimer.Stop();
                    _pendingRevealTimer = null;
                }
                overlayHost.Children.Clear();
                overlayHost.Visibility = Visibility.Collapsed;
                if (!swapped && gen == _revealGeneration && applyNewThemeAction != null)
                {
                    swapped = true;
                    applyNewThemeAction();
                }
            }
        }

        private static void EnsurePopTransforms(FrameworkElement elem, out ScaleTransform sc, out TranslateTransform tt)
        {
            elem.RenderTransformOrigin = new Point(0.5, 0.5);
            TransformGroup tg = elem.RenderTransform as TransformGroup;
            if (tg != null && tg.Children.Count == 2 && tg.Children[0] is ScaleTransform && tg.Children[1] is TranslateTransform)
            {
                sc = (ScaleTransform)tg.Children[0];
                tt = (TranslateTransform)tg.Children[1];
                return;
            }
            sc = new ScaleTransform(1.0, 1.0);
            tt = new TranslateTransform(0.0, 0.0);
            tg = new TransformGroup();
            tg.Children.Add(sc);
            tg.Children.Add(tt);
            elem.RenderTransform = tg;
        }

        public static void AnimateOpacity(UIElement elem, double from, double to, int durationMs)
        {
            if (elem == null) return;
            elem.Opacity = from;
            var opAnim = new DoubleAnimation(from, to, new Duration(TimeSpan.FromMilliseconds(Math.Max(60, durationMs))))
            {
                EasingFunction = _sharedFluidOut
            };
            Timeline.SetDesiredFrameRate(opAnim, _targetFrameRate);
            elem.BeginAnimation(UIElement.OpacityProperty, opAnim);
        }

        public static void AnimatePopIn(FrameworkElement elem, int durationMs)
        {
            if (elem == null) return;
            ScaleTransform scale;
            TranslateTransform trans;
            EnsurePopTransforms(elem, out scale, out trans);
            scale.ScaleX = 0.955;
            scale.ScaleY = 0.955;
            trans.Y = 6.0;
            elem.Opacity = 0.0;

            int safeMs = Math.Min(195, Math.Max(140, durationMs));
            var dur = new Duration(TimeSpan.FromMilliseconds(safeMs));
            var opDur = new Duration(TimeSpan.FromMilliseconds(95));

            var opAnim = new DoubleAnimation(0.0, 1.0, opDur) { EasingFunction = _sharedSnapOut };
            var sxAnim = new DoubleAnimation(0.955, 1.0, dur) { EasingFunction = _sharedSnapOut };
            var syAnim = new DoubleAnimation(0.955, 1.0, dur) { EasingFunction = _sharedSnapOut };
            var yAnim = new DoubleAnimation(6.0, 0.0, dur) { EasingFunction = _sharedSnapOut };
            Timeline.SetDesiredFrameRate(opAnim, _targetFrameRate);
            Timeline.SetDesiredFrameRate(sxAnim, _targetFrameRate);
            Timeline.SetDesiredFrameRate(syAnim, _targetFrameRate);
            Timeline.SetDesiredFrameRate(yAnim, _targetFrameRate);

            elem.BeginAnimation(UIElement.OpacityProperty, opAnim);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, sxAnim);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, syAnim);
            trans.BeginAnimation(TranslateTransform.YProperty, yAnim);
        }

        public static void AnimatePopOut(FrameworkElement elem, int durationMs, Action onCompleted)
        {
            if (elem == null)
            {
                if (onCompleted != null) onCompleted();
                return;
            }
            ScaleTransform scale;
            TranslateTransform trans;
            EnsurePopTransforms(elem, out scale, out trans);

            int safeMs = Math.Max(90, Math.Min(130, durationMs > 0 ? durationMs : 110));
            var dur = new Duration(TimeSpan.FromMilliseconds(safeMs));

            var opAnim = new DoubleAnimation(0.0, dur) { EasingFunction = _sharedSnapOut };
            var sxAnim = new DoubleAnimation(0.96, dur) { EasingFunction = _sharedSnapOut };
            var syAnim = new DoubleAnimation(0.96, dur) { EasingFunction = _sharedSnapOut };
            var yAnim = new DoubleAnimation(4.0, dur) { EasingFunction = _sharedSnapOut };
            Timeline.SetDesiredFrameRate(opAnim, _targetFrameRate);
            Timeline.SetDesiredFrameRate(sxAnim, _targetFrameRate);
            Timeline.SetDesiredFrameRate(syAnim, _targetFrameRate);
            Timeline.SetDesiredFrameRate(yAnim, _targetFrameRate);

            bool fired = false;
            opAnim.Completed += delegate
            {
                if (fired) return;
                fired = true;
                elem.BeginAnimation(UIElement.OpacityProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                trans.BeginAnimation(TranslateTransform.YProperty, null);
                elem.Opacity = 1.0;
                scale.ScaleX = 1.0;
                scale.ScaleY = 1.0;
                trans.Y = 0.0;
                if (onCompleted != null) onCompleted();
            };

            elem.BeginAnimation(UIElement.OpacityProperty, opAnim);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, sxAnim);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, syAnim);
            trans.BeginAnimation(TranslateTransform.YProperty, yAnim);
        }

        public static void AnimateCornerPopIn(FrameworkElement elem, Point origin, int durationMs)
        {
            if (elem == null) return;
            ScaleTransform scale;
            TranslateTransform trans;
            EnsurePopTransforms(elem, out scale, out trans);
            elem.RenderTransformOrigin = origin;
            scale.ScaleX = 0.88;
            scale.ScaleY = 0.88;
            trans.X = 0.0;
            trans.Y = 12.0;
            elem.Opacity = 0.0;

            int safeMs = Math.Min(210, Math.Max(150, durationMs));
            var dur = new Duration(TimeSpan.FromMilliseconds(safeMs));
            var opDur = new Duration(TimeSpan.FromMilliseconds(110));

            var opAnim = new DoubleAnimation(0.0, 1.0, opDur) { EasingFunction = _sharedSnapOut };
            var sxAnim = new DoubleAnimation(0.88, 1.0, dur) { EasingFunction = _sharedSnapOut };
            var syAnim = new DoubleAnimation(0.88, 1.0, dur) { EasingFunction = _sharedSnapOut };
            var yAnim = new DoubleAnimation(12.0, 0.0, dur) { EasingFunction = _sharedSnapOut };
            Timeline.SetDesiredFrameRate(opAnim, _targetFrameRate);
            Timeline.SetDesiredFrameRate(sxAnim, _targetFrameRate);
            Timeline.SetDesiredFrameRate(syAnim, _targetFrameRate);
            Timeline.SetDesiredFrameRate(yAnim, _targetFrameRate);

            elem.BeginAnimation(UIElement.OpacityProperty, opAnim);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, sxAnim);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, syAnim);
            trans.BeginAnimation(TranslateTransform.YProperty, yAnim);
        }

        public static void AnimateCornerPopOut(FrameworkElement elem, Point origin, int durationMs, Action onCompleted)
        {
            if (elem == null)
            {
                if (onCompleted != null) onCompleted();
                return;
            }
            ScaleTransform scale;
            TranslateTransform trans;
            EnsurePopTransforms(elem, out scale, out trans);
            elem.RenderTransformOrigin = origin;

            int safeMs = Math.Max(95, Math.Min(140, durationMs > 0 ? durationMs : 130));
            var dur = new Duration(TimeSpan.FromMilliseconds(safeMs));

            var opAnim = new DoubleAnimation(0.0, dur) { EasingFunction = _sharedSnapOut };
            var sxAnim = new DoubleAnimation(0.90, dur) { EasingFunction = _sharedSnapOut };
            var syAnim = new DoubleAnimation(0.90, dur) { EasingFunction = _sharedSnapOut };
            var yAnim = new DoubleAnimation(10.0, dur) { EasingFunction = _sharedSnapOut };
            Timeline.SetDesiredFrameRate(opAnim, _targetFrameRate);
            Timeline.SetDesiredFrameRate(sxAnim, _targetFrameRate);
            Timeline.SetDesiredFrameRate(syAnim, _targetFrameRate);
            Timeline.SetDesiredFrameRate(yAnim, _targetFrameRate);

            bool fired = false;
            opAnim.Completed += delegate
            {
                if (fired) return;
                fired = true;
                elem.BeginAnimation(UIElement.OpacityProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                trans.BeginAnimation(TranslateTransform.YProperty, null);
                elem.Opacity = 1.0;
                scale.ScaleX = 1.0;
                scale.ScaleY = 1.0;
                trans.Y = 0.0;
                if (onCompleted != null) onCompleted();
            };

            elem.BeginAnimation(UIElement.OpacityProperty, opAnim);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, sxAnim);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, syAnim);
            trans.BeginAnimation(TranslateTransform.YProperty, yAnim);
        }
    }
}
