using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

// A separate non-activating surface so recording never moves focus away
// from the target field. The caller passes status messages, never dictation.
internal sealed class VoiceIndicator
{
    const int GWL_EXSTYLE = -20;
    const int WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    readonly Ellipse dot = new Ellipse { Width = 10, Height = 10, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock label = new TextBlock {
        Foreground = Brushes.White, Margin = new Thickness(11, 0, 0, 0),
        TextWrapping = TextWrapping.Wrap, MaxWidth = 440
    };
    readonly TextBlock elapsed = new TextBlock {
        Foreground = Brushes.PaleTurquoise, FontFamily = new FontFamily("Segoe UI"),
        Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center
    };
    readonly Stopwatch watch = new Stopwatch();
    readonly DispatcherTimer timer = new DispatcherTimer();
    readonly Border content;
    Window toast;

    internal VoiceIndicator()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(dot);
        row.Children.Add(label);
        row.Children.Add(elapsed);
        content = new Border {
            Background = new SolidColorBrush(Color.FromRgb(22, 35, 31)),
            CornerRadius = new CornerRadius(22), Padding = new Thickness(20, 12, 20, 12), Child = row
        };
        label.FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
        label.FontSize = elapsed.FontSize = 15;
        label.FontWeight = elapsed.FontWeight = FontWeights.SemiBold;
        timer.Tick += delegate {
            if (watch.IsRunning) elapsed.Text = watch.Elapsed.ToString(@"mm\:ss");
            else Hide();
        };
    }

    Window CreateWindow()
    {
        var window = new Window {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            Background = Brushes.Transparent, AllowsTransparency = true, Topmost = true,
            ShowInTaskbar = false, ShowActivated = false, Focusable = false,
            IsHitTestVisible = false, WindowStartupLocation = WindowStartupLocation.Manual,
            Content = content, UseLayoutRounding = true
        };
        window.SourceInitialized += delegate {
            var handle = new WindowInteropHelper(window).Handle;
            var style = GetWindowLong(handle, GWL_EXSTYLE);
            SetWindowLong(handle, GWL_EXSTYLE, style | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT);
        };
        return window;
    }

    internal Border Layout(string phase, string note)
    {
        bool recording = phase == "recording";
        dot.Fill = recording ? Brushes.LightCoral : phase == "error" ? Brushes.SandyBrown :
                   phase == "cancelled" ? Brushes.Silver : Brushes.Aquamarine;
        elapsed.Visibility = recording ? Visibility.Visible : Visibility.Collapsed;
        elapsed.Text = "00:00";
        label.Text = note;
        content.Measure(new Size(Double.PositiveInfinity, Double.PositiveInfinity));
        content.Arrange(new Rect(content.DesiredSize));
        return content;
    }

    internal void Show(Window main, string phase, string note)
    {
        timer.Stop();
        if (phase == "idle") { Hide(); return; }
        if (toast == null) toast = CreateWindow();
        Layout(phase, note);
        var bounds = System.Windows.Forms.Screen.FromHandle(GetForegroundWindow()).WorkingArea;
        var scale = PresentationSource.FromVisual(main).CompositionTarget.TransformFromDevice;
        toast.Width = Math.Ceiling(content.DesiredSize.Width);
        toast.Height = Math.Ceiling(content.DesiredSize.Height);
        toast.Left = Math.Round((bounds.Left + bounds.Width / 2.0) * scale.M11 - toast.Width / 2);
        toast.Top = Math.Round(bounds.Bottom * scale.M22 - toast.Height - 38);
        if (!toast.IsVisible) toast.Show();
        if (phase == "recording")
        {
            if (!watch.IsRunning) watch.Restart();
            timer.Interval = TimeSpan.FromMilliseconds(250);
            timer.Start();
        }
        else
        {
            watch.Reset();
            if (phase == "done" || phase == "cancelled" || phase == "error")
            {
                timer.Interval = TimeSpan.FromSeconds(phase == "error" ? 6 : 2);
                timer.Start();
            }
        }
    }

    void Hide()
    {
        timer.Stop();
        watch.Reset();
        if (toast != null) toast.Hide();
    }

    internal void Close()
    {
        timer.Stop();
        if (toast != null) toast.Close();
    }
}
