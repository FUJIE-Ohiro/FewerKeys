using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Media.Animation;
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
    readonly Canvas meter = new Canvas{Width=179,Height=26};
    readonly Rectangle[] bars = new Rectangle[21];
    readonly double[] levels = new double[11];
    readonly System.Diagnostics.Stopwatch received = new System.Diagnostics.Stopwatch();
    readonly TextBlock clock = new TextBlock { FontSize=14, FontWeight=FontWeights.SemiBold, FontFamily=new FontFamily("Consolas") };
    readonly System.Diagnostics.Stopwatch elapsed = new System.Diagnostics.Stopwatch();
    int duration, previous=-1;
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
        Canvas.SetLeft(clock,135);Canvas.SetTop(clock,5);meter.Children.Add(clock);
        meterTimer.Tick+=delegate{
            Countdown(duration-(int)elapsed.Elapsed.TotalSeconds);
            if(!received.IsRunning || received.ElapsedMilliseconds>140) PushLevel(0);
        };
    }

    internal void Countdown(int seconds)
    {
        int left=Math.Max(0,seconds);
        if(left==previous)return;
        previous=left;
        clock.Text=String.Format("{0:00}:{1:00}",left/60,left%60);
        clock.Foreground=left<=5?Brushes.Salmon:left<=15?Brushes.Gold:Brushes.Aquamarine;
        if(left<=15)content.Background=new SolidColorBrush(Color.FromRgb(108,49,31));
    }

    void StopMotion()
    {
        elapsed.Reset();
        symbol.BeginAnimation(UIElement.OpacityProperty,null);
        symbol.RenderTransform=Transform.Identity;
        content.Background=new SolidColorBrush(Color.FromRgb(20,46,40));
    }
    void Animate(string phase)
    {
        if(!SystemParameters.ClientAreaAnimation)return;
        if(IsLoading(phase)) {
            var lift=new TranslateTransform();
            symbol.RenderTransform=lift;
            lift.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(2,-2,TimeSpan.FromMilliseconds(540)){
                AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,EasingFunction=new SineEase()});
            symbol.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.58,1,TimeSpan.FromMilliseconds(540)){
                AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever});
        } else if(phase=="recognizing") {
            var rotation=new RotateTransform(0,14,12);
            symbol.RenderTransform=rotation;
            rotation.BeginAnimation(RotateTransform.AngleProperty,new DoubleAnimation(0,360,TimeSpan.FromMilliseconds(950)){
                RepeatBehavior=RepeatBehavior.Forever});
        } else if(phase=="editing") {
            var pulse=new ScaleTransform(1,1,14,12);
            symbol.RenderTransform=pulse;
            var beat=new DoubleAnimation(.66,1.10,TimeSpan.FromMilliseconds(520)){
                AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,EasingFunction=new SineEase()};
            pulse.BeginAnimation(ScaleTransform.ScaleXProperty,beat);
            pulse.BeginAnimation(ScaleTransform.ScaleYProperty,beat);
            var opacity=beat.Clone();opacity.To=1;symbol.BeginAnimation(UIElement.OpacityProperty,opacity);
        }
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

    internal static bool IsLoading(string phase) {return phase=="loadingSpeech" || phase=="loadingText";}
    internal Border Layout(string phase,int limit=90)
    {
        StopMotion();
        recording=phase=="recording";
        content.Child=recording?(UIElement)meter:symbol;
        if(recording) {
            duration=limit;previous=-1;elapsed.Restart();Countdown(duration);
            received.Reset();
            Array.Clear(levels,0,levels.Length);
            PushLevel(0);
        }
        symbol.Stroke=phase=="error"?Brushes.SandyBrown:Brushes.Aquamarine;
        if(IsLoading(phase))symbol.Stroke=new SolidColorBrush(Color.FromRgb(255,211,133));
        symbol.Data=Geometry.Parse(
            IsLoading(phase)?"M14 3 L25 8 14 13 3 8 Z M3 12 L14 17 25 12 M3 16 L14 21 25 16":
            phase=="error"?"M14 3 L25 21 H3 Z M14 10 V14 M14 17 V17.2":
            phase=="cancelled"?"M7 5 L21 19 M21 5 L7 19":
            phase=="recognizing"?"M14 3 A9 9 0 1 1 5 12":
            phase=="editing"?"M14 3 Q14 12 4 12 Q14 12 14 21 Q14 12 24 12 Q14 12 14 3 Z":
            "M5 12 H6 M13 12 H14 M21 12 H22");
        Animate(phase);
        content.Measure(new Size(Double.PositiveInfinity, Double.PositiveInfinity));
        content.Arrange(new Rect(content.DesiredSize));
        return content;
    }

    internal Rect Bounds { get { return new Rect(toast.Left,toast.Top,toast.Width,toast.Height); } }

    internal void Show(Window main, string phase,int limit=90)
    {
        timer.Stop();meterTimer.Stop();
        if (phase == "idle") { Hide(); return; }
        if (toast == null) toast = CreateWindow();
        Layout(phase,limit);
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
        timer.Stop();meterTimer.Stop();recording=false;received.Reset();StopMotion();
        if (toast != null) toast.Hide();
    }

    internal void Close()
    {
        timer.Stop();meterTimer.Stop();recording=false;received.Reset();StopMotion();
        if (toast != null) toast.Close();
    }
}
