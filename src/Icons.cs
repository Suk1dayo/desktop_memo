using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using WpfBrush = System.Windows.Media.Brush;

namespace DesktopMemo
{
    public static class Icons
    {
        public static readonly string[] AllKeys = new string[]
        {
            "logo", "quadrants", "list", "calendar", "sticky", "package", "sparkles", "settings", "sidebar_toggle",
            "pin", "pin_top", "window", "lock", "unlock", "minus", "close", "help", "sun", "moon", "sync",
            "user", "chevron_left", "chevron_right", "plus", "check", "trash", "edit", "copy", "undo", "search",
            "sliders", "mic", "image", "folder", "file", "globe", "keyboard", "cloud", "bell", "book",
            "download", "upload", "external", "refresh", "eye", "eye_off", "layers", "info", "alert"
        };

        public static FrameworkElement Make(string name, double size, WpfBrush stroke)
        {
            return Make(name, size, stroke, 1.75);
        }

        public static FrameworkElement Make(string name, double size, WpfBrush stroke, double strokeThickness)
        {
            var canvas = new Canvas
            {
                Width = 24,
                Height = 24,
                SnapsToDevicePixels = false
            };

            string key = (name ?? "").Trim().ToLowerInvariant();
            WpfBrush brush = stroke ?? Brushes.Black;

            if (key == "logo")
            {
                // Rounded note with folded corner and two lines
                AddPath(canvas, "M 6,3 L 15,3 L 20,8 L 20,19 C 20,20.1 19.1,21 18,21 L 6,21 C 4.9,21 4,20.1 4,19 L 4,5 C 4,3.9 4.9,3 6,3 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 14.5,3 L 14.5,8.5 L 20,8.5", brush, strokeThickness, null);
                AddPath(canvas, "M 8,13 L 16,13 M 8,16.5 L 13.5,16.5", brush, strokeThickness, null);
            }
            else if (key == "quadrants")
            {
                AddPath(canvas, "M 4,4 L 10,4 C 10.6,4 11,4.4 11,5 L 11,10 C 11,10.6 10.6,11 10,11 L 4,11 C 3.4,11 3,10.6 3,10 L 3,5 C 3,4.4 3.4,4 4,4 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 14,4 L 20,4 C 20.6,4 21,4.4 21,5 L 21,10 C 21,10.6 20.6,11 20,11 L 14,11 C 13.4,11 13,10.6 13,10 L 13,5 C 13,4.4 13.4,4 14,4 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 4,13 L 10,13 C 10.6,13 11,13.4 11,14 L 11,20 C 11,20.6 10.6,21 10,21 L 4,21 C 3.4,21 3,20.6 3,20 L 3,14 C 3,13.4 3.4,13 4,13 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 14,13 L 20,13 C 20.6,13 21,13.4 21,14 L 21,20 C 21,20.6 20.6,21 20,21 L 14,21 C 13.4,21 13,20.6 13,20 L 13,14 C 13,13.4 13.4,13 14,13 Z", brush, strokeThickness, null);
            }
            else if (key == "list")
            {
                AddPath(canvas, "M 9,6 L 20,6 M 9,12 L 20,12 M 9,18 L 20,18", brush, strokeThickness, null);
                AddPath(canvas, "M 4,6 L 5,6 M 4,12 L 5,12 M 4,18 L 5,18", brush, strokeThickness + 0.6, null);
            }
            else if (key == "calendar")
            {
                AddPath(canvas, "M 5,5 L 19,5 C 20.1,5 21,5.9 21,7 L 21,19 C 21,20.1 20.1,21 19,21 L 5,21 C 3.9,21 3,20.1 3,19 L 3,7 C 3,5.9 3.9,5 5,5 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 3,10 L 21,10 M 8,3 L 8,7 M 16,3 L 16,7", brush, strokeThickness, null);
                AddPath(canvas, "M 8,14 L 10,14 M 14,14 L 16,14 M 8,17.5 L 10,17.5", brush, strokeThickness, null);
            }
            else if (key == "sticky")
            {
                AddPath(canvas, "M 5,3 L 19,3 C 20.1,3 21,3.9 21,5 L 21,14 L 14,21 L 5,21 C 3.9,21 3,20.1 3,19 L 3,5 C 3,3.9 3.9,3 5,3 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 14,21 L 14,15 C 14,14.4 14.4,14 15,14 L 21,14", brush, strokeThickness, null);
            }
            else if (key == "package")
            {
                AddPath(canvas, "M 12,3 L 20,7.5 L 20,16.5 L 12,21 L 4,16.5 L 4,7.5 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 4,7.5 L 12,12 L 20,7.5 M 12,12 L 12,21", brush, strokeThickness, null);
                AddPath(canvas, "M 8,5.2 L 16,9.7", brush, strokeThickness, null);
            }
            else if (key == "sparkles")
            {
                AddPath(canvas, "M 12,3 L 13.8,8.6 L 19.5,10.5 L 13.8,12.4 L 12,18 L 10.2,12.4 L 4.5,10.5 L 10.2,8.6 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 18.5,16 L 19.2,18 L 21,18.7 L 19.2,19.4 L 18.5,21.2 L 17.8,19.4 L 16,18.7 L 17.8,18 Z", brush, Math.Max(1.3, strokeThickness - 0.3), null);
            }
            else if (key == "settings")
            {
                AddPath(canvas, "M 12,8.5 A 3.5,3.5 0 1 1 11.99,8.5 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 19.4,15 A 1.6,1.6 0 0 0 19.7,16.8 L 19.8,16.9 A 2,2 0 1 1 17,19.7 L 16.9,19.6 A 1.6,1.6 0 0 0 15.1,19.3 A 1.6,1.6 0 0 0 14,20.8 L 14,21 A 2,2 0 1 1 10,21 L 10,20.9 A 1.6,1.6 0 0 0 8.9,19.4 A 1.6,1.6 0 0 0 7.1,19.7 L 7,19.8 A 2,2 0 1 1 4.2,17 L 4.3,16.9 A 1.6,1.6 0 0 0 4.6,15.1 A 1.6,1.6 0 0 0 3.1,14 L 3,14 A 2,2 0 1 1 3,10 L 3.1,10 A 1.6,1.6 0 0 0 4.6,8.9 A 1.6,1.6 0 0 0 4.3,7.1 L 4.2,7 A 2,2 0 1 1 7,4.2 L 7.1,4.3 A 1.6,1.6 0 0 0 8.9,4.6 L 9,4.6 A 1.6,1.6 0 0 0 10,3.1 L 10,3 A 2,2 0 1 1 14,3 L 14,3.1 A 1.6,1.6 0 0 0 15,4.6 A 1.6,1.6 0 0 0 16.8,4.3 L 16.9,4.2 A 2,2 0 1 1 19.7,7 L 19.6,7.1 A 1.6,1.6 0 0 0 19.3,8.9 L 19.3,9 A 1.6,1.6 0 0 0 20.8,10 L 21,10 A 2,2 0 1 1 21,14 L 20.9,14 A 1.6,1.6 0 0 0 19.4,15 Z", brush, strokeThickness, null);
            }
            else if (key == "sidebar_toggle")
            {
                AddPath(canvas, "M 5,4 L 19,4 C 20.1,4 21,4.9 21,6 L 21,18 C 21,19.1 20.1,20 19,20 L 5,20 C 3.9,20 3,19.1 3,18 L 3,6 C 3,4.9 3.9,4 5,4 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 9,4 L 9,20", brush, strokeThickness, null);
            }
            else if (key == "pin")
            {
                AddPath(canvas, "M 14.5,3.5 L 20.5,9.5 L 18,12 L 15,11.5 L 11,15.5 L 8.5,13 L 12.5,9 L 12,6 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 9.8,14.2 L 4.5,19.5", brush, strokeThickness, null);
            }
            else if (key == "pin_top")
            {
                AddPath(canvas, "M 12,3 L 16.5,3 L 15.5,9 L 19,12.5 L 5,12.5 L 8.5,9 L 7.5,3 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 12,12.5 L 12,21", brush, strokeThickness, null);
            }
            else if (key == "window")
            {
                AddPath(canvas, "M 5,4 L 19,4 C 20.1,4 21,4.9 21,6 L 21,18 C 21,19.1 20.1,20 19,20 L 5,20 C 3.9,20 3,19.1 3,18 L 3,6 C 3,4.9 3.9,4 5,4 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 3,9 L 21,9", brush, strokeThickness, null);
            }
            else if (key == "lock")
            {
                AddPath(canvas, "M 6,11 L 18,11 C 19.1,11 20,11.9 20,13 L 20,19 C 20,20.1 19.1,21 18,21 L 6,21 C 4.9,21 4,20.1 4,19 L 4,13 C 4,11.9 4.9,11 6,11 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 8,11 L 8,7.5 A 4,4 0 0 1 16,7.5 L 16,11", brush, strokeThickness, null);
            }
            else if (key == "unlock")
            {
                AddPath(canvas, "M 6,11 L 18,11 C 19.1,11 20,11.9 20,13 L 20,19 C 20,20.1 19.1,21 18,21 L 6,21 C 4.9,21 4,20.1 4,19 L 4,13 C 4,11.9 4.9,11 6,11 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 8,11 L 8,7.5 A 4,4 0 0 1 15.3,5.2", brush, strokeThickness, null);
            }
            else if (key == "minus")
            {
                AddPath(canvas, "M 5,12 L 19,12", brush, strokeThickness, null);
            }
            else if (key == "close")
            {
                AddPath(canvas, "M 6,6 L 18,18 M 18,6 L 6,18", brush, strokeThickness, null);
            }
            else if (key == "help")
            {
                AddPath(canvas, "M 12,3 A 9,9 0 1 1 11.99,3 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 9.6,9.5 A 2.5,2.5 0 1 1 13.8,11.4 C 13,12 12,12.5 12,14", brush, strokeThickness, null);
                AddPath(canvas, "M 12,17.2 L 12,17.4", brush, strokeThickness + 0.5, null);
            }
            else if (key == "sun")
            {
                AddPath(canvas, "M 12,7.5 A 4.5,4.5 0 1 1 11.99,7.5 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 12,2.5 L 12,4.5 M 12,19.5 L 12,21.5 M 2.5,12 L 4.5,12 M 19.5,12 L 21.5,12 M 5.3,5.3 L 6.7,6.7 M 17.3,17.3 L 18.7,18.7 M 18.7,5.3 L 17.3,6.7 M 6.7,17.3 L 5.3,18.7", brush, strokeThickness, null);
            }
            else if (key == "moon")
            {
                AddPath(canvas, "M 20,14.5 A 8.5,8.5 0 1 1 9.5,4 A 6.8,6.8 0 0 0 20,14.5 Z", brush, strokeThickness, null);
            }
            else if (key == "sync" || key == "refresh")
            {
                AddPath(canvas, "M 20,11 A 8,8 0 0 0 6.3,5.3 L 4,7.5", brush, strokeThickness, null);
                AddPath(canvas, "M 4,3.5 L 4,7.5 L 8,7.5", brush, strokeThickness, null);
                AddPath(canvas, "M 4,13 A 8,8 0 0 0 17.7,18.7 L 20,16.5", brush, strokeThickness, null);
                AddPath(canvas, "M 20,20.5 L 20,16.5 L 16,16.5", brush, strokeThickness, null);
            }
            else if (key == "user")
            {
                AddPath(canvas, "M 12,4 A 4,4 0 1 1 11.99,4 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 4.5,20 C 4.5,16.2 7.9,14 12,14 C 16.1,14 19.5,16.2 19.5,20", brush, strokeThickness, null);
            }
            else if (key == "chevron_left")
            {
                AddPath(canvas, "M 15,6 L 9,12 L 15,18", brush, strokeThickness, null);
            }
            else if (key == "chevron_right")
            {
                AddPath(canvas, "M 9,6 L 15,12 L 9,18", brush, strokeThickness, null);
            }
            else if (key == "plus")
            {
                AddPath(canvas, "M 12,5 L 12,19 M 5,12 L 19,12", brush, strokeThickness, null);
            }
            else if (key == "check")
            {
                AddPath(canvas, "M 5,12.5 L 9.8,17.2 L 19,7.5", brush, strokeThickness + 0.2, null);
            }
            else if (key == "trash")
            {
                AddPath(canvas, "M 4,7 L 20,7 M 9,7 L 9,4.5 C 9,4 9.4,3.5 10,3.5 L 14,3.5 C 14.6,3.5 15,4 15,4.5 L 15,7", brush, strokeThickness, null);
                AddPath(canvas, "M 6,7 L 7,19.5 C 7.1,20.4 7.8,21 8.7,21 L 15.3,21 C 16.2,21 16.9,20.4 17,19.5 L 18,7", brush, strokeThickness, null);
                AddPath(canvas, "M 10,11 L 10,17 M 14,11 L 14,17", brush, strokeThickness, null);
            }
            else if (key == "edit")
            {
                AddPath(canvas, "M 16.5,3.5 L 20.5,7.5 L 8.5,19.5 L 4,20 L 4.5,15.5 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 14.5,5.5 L 18.5,9.5", brush, strokeThickness, null);
            }
            else if (key == "copy")
            {
                AddPath(canvas, "M 9,9 L 19,9 C 20.1,9 21,9.9 21,11 L 21,19 C 21,20.1 20.1,21 19,21 L 9,21 C 7.9,21 7,20.1 7,19 L 7,11 C 7,9.9 7.9,9 9,9 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 5,15 L 4,15 C 3.4,15 3,14.6 3,14 L 3,5 C 3,3.9 3.9,3 5,3 L 14,3 C 14.6,3 15,3.4 15,4 L 15,5", brush, strokeThickness, null);
            }
            else if (key == "undo")
            {
                AddPath(canvas, "M 9,14 L 4,9 L 9,4", brush, strokeThickness, null);
                AddPath(canvas, "M 4,9 L 14.5,9 A 5.5,5.5 0 0 1 14.5,20 L 11,20", brush, strokeThickness, null);
            }
            else if (key == "search")
            {
                AddPath(canvas, "M 11,4 A 7,7 0 1 1 10.99,4 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 16.2,16.2 L 20.5,20.5", brush, strokeThickness, null);
            }
            else if (key == "sliders")
            {
                AddPath(canvas, "M 4,6 L 10,6 M 14,6 L 20,6 M 4,12 L 14,12 M 18,12 L 20,12 M 4,18 L 7,18 M 11,18 L 20,18", brush, strokeThickness, null);
                AddPath(canvas, "M 12,4 L 12,8 M 16,10 L 16,14 M 9,16 L 9,20", brush, strokeThickness + 0.3, null);
            }
            else if (key == "mic")
            {
                AddPath(canvas, "M 12,3 C 13.7,3 15,4.3 15,6 L 15,12 C 15,13.7 13.7,15 12,15 C 10.3,15 9,13.7 9,12 L 9,6 C 9,4.3 10.3,3 12,3 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 6,11.5 A 6,6 0 0 0 18,11.5 M 12,17.5 L 12,21 M 8.5,21 L 15.5,21", brush, strokeThickness, null);
            }
            else if (key == "image")
            {
                AddPath(canvas, "M 5,4 L 19,4 C 20.1,4 21,4.9 21,6 L 21,18 C 21,19.1 20.1,20 19,20 L 5,20 C 3.9,20 3,19.1 3,18 L 3,6 C 3,4.9 3.9,4 5,4 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 8.5,8.5 A 1.5,1.5 0 1 1 8.49,8.5 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 21,15 L 16,10 L 6,20", brush, strokeThickness, null);
            }
            else if (key == "folder")
            {
                AddPath(canvas, "M 3,6.5 C 3,5.4 3.9,4.5 5,4.5 L 9.5,4.5 L 11.5,7 L 19,7 C 20.1,7 21,7.9 21,9 L 21,18 C 21,19.1 20.1,20 19,20 L 5,20 C 3.9,20 3,19.1 3,18 Z", brush, strokeThickness, null);
            }
            else if (key == "file")
            {
                AddPath(canvas, "M 6,3 L 14,3 L 19,8 L 19,19 C 19,20.1 18.1,21 17,21 L 6,21 C 4.9,21 4,20.1 4,19 L 4,5 C 4,3.9 4.9,3 6,3 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 14,3 L 14,8 L 19,8 M 8,13 L 15,13 M 8,16.5 L 13,16.5", brush, strokeThickness, null);
            }
            else if (key == "globe")
            {
                AddPath(canvas, "M 12,3 A 9,9 0 1 1 11.99,3 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 3,12 L 21,12 M 12,3 C 14.8,5.8 16,8.8 16,12 C 16,15.2 14.8,18.2 12,21 C 9.2,18.2 8,15.2 8,12 C 8,8.8 9.2,5.8 12,3 Z", brush, strokeThickness, null);
            }
            else if (key == "keyboard")
            {
                AddPath(canvas, "M 4,6 L 20,6 C 21.1,6 22,6.9 22,8 L 22,16 C 22,17.1 21.1,18 20,18 L 4,18 C 2.9,18 2,17.1 2,16 L 2,8 C 2,6.9 2.9,6 4,6 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 6,10 L 7,10 M 10,10 L 11,10 M 14,10 L 15,10 M 17.5,10 L 18.5,10 M 7,14 L 17,14", brush, strokeThickness, null);
            }
            else if (key == "cloud")
            {
                AddPath(canvas, "M 7,18 L 17.5,18 A 3.5,3.5 0 0 0 18.1,11 A 5.5,5.5 0 0 0 7.4,9.6 A 4.2,4.2 0 0 0 7,18 Z", brush, strokeThickness, null);
            }
            else if (key == "bell")
            {
                AddPath(canvas, "M 18,16 L 6,16 L 7.5,13.5 L 7.5,10 A 4.5,4.5 0 0 1 16.5,10 L 16.5,13.5 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 10.2,19 A 2,2 0 0 0 13.8,19", brush, strokeThickness, null);
            }
            else if (key == "book")
            {
                AddPath(canvas, "M 5,4 L 18,4 C 19.1,4 20,4.9 20,6 L 20,20 L 6,20 C 4.9,20 4,19.1 4,18 L 4,5 C 4,4.4 4.4,4 5,4 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 4,17 L 20,17 M 8.5,4 L 8.5,17", brush, strokeThickness, null);
            }
            else if (key == "download")
            {
                AddPath(canvas, "M 12,4 L 12,15 M 7.5,10.5 L 12,15 L 16.5,10.5 M 4,19 L 20,19", brush, strokeThickness, null);
            }
            else if (key == "upload")
            {
                AddPath(canvas, "M 12,15 L 12,4 M 7.5,8.5 L 12,4 L 16.5,8.5 M 4,19 L 20,19", brush, strokeThickness, null);
            }
            else if (key == "external")
            {
                AddPath(canvas, "M 14,4 L 20,4 L 20,10 M 20,4 L 10,14", brush, strokeThickness, null);
                AddPath(canvas, "M 19,14 L 19,19 C 19,19.6 18.6,20 18,20 L 5,20 C 4.4,20 4,19.6 4,19 L 4,6 C 4,5.4 4.4,5 5,5 L 10,5", brush, strokeThickness, null);
            }
            else if (key == "eye")
            {
                AddPath(canvas, "M 2.5,12 C 4.8,7.5 8.2,5.5 12,5.5 C 15.8,5.5 19.2,7.5 21.5,12 C 19.2,16.5 15.8,18.5 12,18.5 C 8.2,18.5 4.8,16.5 2.5,12 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 12,9.2 A 2.8,2.8 0 1 1 11.99,9.2 Z", brush, strokeThickness, null);
            }
            else if (key == "eye_off")
            {
                AddPath(canvas, "M 3,3 L 21,21", brush, strokeThickness, null);
                AddPath(canvas, "M 9.8,9.9 A 3,3 0 0 0 14.1,14.2", brush, strokeThickness, null);
                AddPath(canvas, "M 6.5,6.8 C 4.9,8.1 3.5,9.8 2.5,12 C 4.8,16.5 8.2,18.5 12,18.5 C 14,18.5 15.9,17.9 17.5,16.8", brush, strokeThickness, null);
                AddPath(canvas, "M 10.6,5.6 C 11.1,5.5 11.5,5.5 12,5.5 C 15.8,5.5 19.2,7.5 21.5,12 C 20.8,13.3 20,14.5 19,15.5", brush, strokeThickness, null);
            }
            else if (key == "layers")
            {
                AddPath(canvas, "M 12,3 L 21,8 L 12,13 L 3,8 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 3,12.5 L 12,17.5 L 21,12.5 M 3,16.5 L 12,21.5 L 21,16.5", brush, strokeThickness, null);
            }
            else if (key == "info")
            {
                AddPath(canvas, "M 12,3 A 9,9 0 1 1 11.99,3 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 12,11 L 12,16.5 M 12,7.8 L 12,8", brush, strokeThickness + 0.3, null);
            }
            else if (key == "alert")
            {
                AddPath(canvas, "M 12,3.5 L 21,19.5 L 3,19.5 Z", brush, strokeThickness, null);
                AddPath(canvas, "M 12,9.5 L 12,14 M 12,16.8 L 12,17", brush, strokeThickness + 0.2, null);
            }
            else
            {
                // Fallback circle
                AddPath(canvas, "M 12,5 A 7,7 0 1 1 11.99,5 Z", brush, strokeThickness, null);
            }

            return new Viewbox
            {
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = canvas
            };
        }

        public static StackPanel MakeIconText(string iconName, string text, WpfBrush fg)
        {
            return MakeIconText(iconName, text, fg, 14, 12.5, 6);
        }

        public static StackPanel MakeIconText(string iconName, string text, WpfBrush fg, double iconSize, double fontSize, double spacing)
        {
            var sp = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            var ic = Make(iconName, iconSize, fg);
            ic.Margin = new Thickness(0, 0, spacing, 0);
            sp.Children.Add(ic);
            if (!string.IsNullOrEmpty(text))
            {
                sp.Children.Add(new TextBlock
                {
                    Text = text,
                    FontFamily = ThemeService.AppFontFamily,
                    FontSize = fontSize,
                    Foreground = fg,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            return sp;
        }

        public static void SetStroke(FrameworkElement icon, WpfBrush stroke)
        {
            if (icon == null) return;
            Viewbox vb = icon as Viewbox;
            Canvas canvas = vb != null ? vb.Child as Canvas : icon as Canvas;
            if (canvas == null) return;
            WpfBrush brush = stroke ?? Brushes.Black;
            for (int i = 0; i < canvas.Children.Count; i++)
            {
                System.Windows.Shapes.Path p = canvas.Children[i] as System.Windows.Shapes.Path;
                if (p != null)
                {
                    p.Stroke = brush;
                }
            }
        }

        private static readonly System.Collections.Generic.Dictionary<string, Geometry> _geometryCache =
            new System.Collections.Generic.Dictionary<string, Geometry>(StringComparer.Ordinal);

        private static Geometry GetCachedGeometry(string data)
        {
            Geometry g;
            lock (_geometryCache)
            {
                if (_geometryCache.TryGetValue(data, out g)) return g;
                g = Geometry.Parse(data);
                if (g.CanFreeze) g.Freeze();
                _geometryCache[data] = g;
                return g;
            }
        }

        private static void AddPath(Canvas canvas, string data, WpfBrush stroke, double strokeThickness, WpfBrush fill)
        {
            var p = new System.Windows.Shapes.Path
            {
                Data = GetCachedGeometry(data),
                Stroke = stroke,
                StrokeThickness = strokeThickness,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Fill = fill
            };
            canvas.Children.Add(p);
        }
    }
}
