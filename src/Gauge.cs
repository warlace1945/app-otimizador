using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace WindowsBoost
{
    // Conta-giros da tela inicial: cada traço aceso é uma parte dos ajustes recomendados já ativos.
    class Gauge : FrameworkElement
    {
        public static readonly DependencyProperty ValueProperty = DependencyProperty.Register("Value", typeof(double), typeof(Gauge),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        const int Ticks = 45;

        public void Go(double to, bool animate)
        {
            if (animate && SystemParameters.ClientAreaAnimation)
                BeginAnimation(ValueProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(900)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            else { BeginAnimation(ValueProperty, null); SetValue(ValueProperty, to); }
        }

        static Color Mix(Color a, Color b, double t)
        {
            return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        }

        protected override void OnRender(DrawingContext dc)
        {
            double v = (double)GetValue(ValueProperty), r = Math.Min(ActualWidth, ActualHeight) / 2;
            var c = new Point(ActualWidth / 2, ActualHeight / 2);
            for (int i = 0; i < Ticks; i++)
            {
                double t = i / (Ticks - 1.0), a = (135 + 270 * t) * Math.PI / 180;
                bool on = v > 0 && t <= v + 0.0001, major = i % 11 == 0;
                var dir = new Vector(Math.Cos(a), Math.Sin(a));
                var color = on ? Mix(Color.FromRgb(0xF3, 0xC9, 0x69), Color.FromRgb(0xFF, 0x64, 0x5C), t) : Color.FromRgb(0x4A, 0x40, 0x56);
                var pen = new Pen(new SolidColorBrush(color), 5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                dc.DrawLine(pen, c + dir * (r - (major ? 28 : 22)), c + dir * (r - 4));
            }
        }
    }
}
