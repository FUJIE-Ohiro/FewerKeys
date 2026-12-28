using System;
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

    readonly System.Windows.Shapes.Path symbol = new System.Windows.Shapes.Path {
        StrokeThickness=2,Width=28,Height=24,StrokeLineJoin=PenLineJoin.Round,
        StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round
    };
    readonly DispatcherTimer timer = new DispatcherTimer();
    readonly DispatcherTimer meterTimer = new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(40)};
    readonly Canvas meter = new Canvas{Width=128,Height=26};
    readonly Rectangle[] bars = new Rectangle[21];
    readonly double[] levels = new double[11];
    readonly System.Diagnostics.Stopwatch received = new System.Diagnostics.Stopwatch();
    bool recording;
    readonly Border content;
    Window toast;

    internal VoiceIndicator()
    {
        content = new Border {
            Background = new SolidColorBrush(Color.FromRgb(20, 46, 40)),
            CornerRadius = new CornerRadius(21), Padding = new Thickness(15,9,15,9), Child = symbol
        };
        timer.Tick += delegate { Hide(); };
        var mint = new SolidColorBrush(Color.FromRgb(108,230,192));
        for(int i=0;i<bars.Length;i++) {
            var bar=new Rectangle {RadiusX=2,RadiusY=2,Width=4,Height=3,Fill=mint};
            bars[i]=bar; Canvas.SetLeft(bar,2+i*6); meter.Children.Add(bar);
        }
        meterTimer.Tick+=delegate{
            if(!received.IsRunning || received.ElapsedMilliseconds>140) PushLevel(0);
        };
    }

    internal void Level(int value)
    {
        if(!recording)return;
        received.Restart();
        PushLevel(Math.Min(100, Math.Max(0,value))/100.0);
    }
    void PushLevel(double value)
    {
        // Newest RMS at the centre. The outer columns show the preceding 400 ms.
        Array.Copy(levels,0,levels,1,levels.Length-1);
        levels[0]=Math.Max(value,levels[1]*0.63);
        for(int i=0;i<bars.Length;i++) {
            int distance=Math.Abs(i-10);
            var bar=bars[i];
            double energy=levels[distance]*(1-distance*0.045);
            bar.Height=3+21*energy;
            bar.Opacity=0.38+0.62*Math.Min(1,energy*2);
            Canvas.SetTop(bar,(26-bar.Height)/2);
        }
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

    internal Border Layout(string phase)
    {
        recording=phase=="recording";
        content.Child=recording?(UIElement)meter:symbol;
        if(recording) {
            received.Reset();
            Array.Clear(levels,0,levels.Length);
            PushLevel(0);
        }
        symbol.Stroke=phase=="error"?Brushes.SandyBrown:Brushes.Aquamarine;
        symbol.Data=Geometry.Parse(
            phase=="error"?"M14 3 L25 21 H3 Z M14 10 V14 M14 17 V17.2":
            phase=="cancelled"?"M7 5 L21 19 M21 5 L7 19":
            phase=="editing"?"M14 3 Q14 12 4 12 Q14 12 14 21 Q14 12 24 12 Q14 12 14 3 Z":
            "M5 12 H6 M13 12 H14 M21 12 H22");
        content.Measure(new Size(Double.PositiveInfinity, Double.PositiveInfinity));
        content.Arrange(new Rect(content.DesiredSize));
        return content;
    }

    internal void Show(Window main, string phase)
    {
        timer.Stop();meterTimer.Stop();
        if (phase == "idle") { Hide(); return; }
        if (toast == null) toast = CreateWindow();
        Layout(phase);
        if(recording)meterTimer.Start();
        var bounds = System.Windows.Forms.Screen.FromHandle(GetForegroundWindow()).WorkingArea;
        var src = PresentationSource.FromVisual(main);
        var scale = src == null ? Matrix.Identity : src.CompositionTarget.TransformFromDevice;
        toast.Width = Math.Ceiling(content.DesiredSize.Width);
        toast.Height = Math.Ceiling(content.DesiredSize.Height);
        toast.Left = Math.Round((bounds.Left + bounds.Width / 2.0) * scale.M11 - toast.Width / 2);
        toast.Top = Math.Round(bounds.Bottom * scale.M22 - toast.Height - 38);
        if (!toast.IsVisible) toast.Show();
        if (phase=="done" || phase=="cancelled" || phase=="error") {
            timer.Interval = TimeSpan.FromSeconds(phase=="error"?6:2);
            timer.Start();
        }
    }

    void Hide()
    {
        timer.Stop();meterTimer.Stop();recording=false;received.Reset();
        if (toast != null) toast.Hide();
    }

    internal void Close()
    {
        timer.Stop();meterTimer.Stop();recording=false;received.Reset();
        if (toast != null) toast.Close();
    }
}
