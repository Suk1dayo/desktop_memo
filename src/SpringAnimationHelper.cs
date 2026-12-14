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
        private static readonly CubicEase _sharedCubicOut;
        private static readonly ExponentialEase _sharedFluidOut;
        private static readonly BackEase _sharedSpringOut;

        static SpringAnimationHelper()
        {
            _sharedCubicOut = new CubicEase { EasingMode = EasingMode.EaseOut };
            _sharedCubicOut.Freeze();

            _sharedFluidOut = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 5.2 };
            _sharedFluidOut.Freeze();

            _sharedSpringOut = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.34 };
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

            elem.PreviewMouseLeftButtonDown += delegate
            {
                AnimateScale(scale, 0.94, 80, _sharedFluidOut);
            };
            elem.PreviewMouseLeftButtonUp += delegate
            {
                AnimateScale(scale, 1.0, 260, _sharedSpringOut);
            };
            elem.MouseLeave += delegate
            {
                AnimateScale(scale, 1.0, 180, _sharedFluidOut);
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

        public static void AnimateViewTransition(UIElement view, double fromOffsetX, int durationMs)
        {
            if (view == null) return;
            TranslateTransform trans = view.RenderTransform as TranslateTransform;
            if (trans == null)
            {
                trans = new TranslateTransform(fromOffsetX, 0);
                view.RenderTransform = trans;
            }

            int safeMs = Math.Max(90, durationMs);
            var dur = new Duration(TimeSpan.FromMilliseconds(safeMs));

            var opAnim = new DoubleAnimation(0.86, 1.0, new Duration(TimeSpan.FromMilliseconds(Math.Max(70, (int)(safeMs * 0.72)))))
            {
                EasingFunction = _sharedCubicOut
            };
            var xAnim = new DoubleAnimation(fromOffsetX, 0.0, dur)
            {
                EasingFunction = _sharedCubicOut
            };
            Timeline.SetDesiredFrameRate(opAnim, _targetFrameRate);
            Timeline.SetDesiredFrameRate(xAnim, _targetFrameRate);

            view.BeginAnimation(UIElement.OpacityProperty, opAnim);
            trans.BeginAnimation(TranslateTransform.XProperty, xAnim);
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
            scale.ScaleX = 0.90;
            scale.ScaleY = 0.90;
            trans.Y = 10.0;
            elem.Opacity = 0.0;

            int safeMs = Math.Max(180, durationMs);
            var dur = new Duration(TimeSpan.FromMilliseconds(safeMs));
            var opDur = new Duration(TimeSpan.FromMilliseconds(Math.Max(90, (int)(safeMs * 0.62))));

            var opAnim = new DoubleAnimation(0.0, 1.0, opDur) { EasingFunction = _sharedFluidOut };
            var sxAnim = new DoubleAnimation(0.90, 1.0, dur) { EasingFunction = _sharedSpringOut };
            var syAnim = new DoubleAnimation(0.90, 1.0, dur) { EasingFunction = _sharedSpringOut };
            var yAnim = new DoubleAnimation(10.0, 0.0, dur) { EasingFunction = _sharedSpringOut };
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

            int safeMs = Math.Max(110, durationMs);
            var dur = new Duration(TimeSpan.FromMilliseconds(safeMs));

            var opAnim = new DoubleAnimation(0.0, dur) { EasingFunction = _sharedFluidOut };
            var sxAnim = new DoubleAnimation(0.90, dur) { EasingFunction = _sharedFluidOut };
            var syAnim = new DoubleAnimation(0.90, dur) { EasingFunction = _sharedFluidOut };
            var yAnim = new DoubleAnimation(8.0, dur) { EasingFunction = _sharedFluidOut };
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
