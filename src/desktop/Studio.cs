using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Input;
using Map=System.Collections.Generic.Dictionary<string,object>;

internal sealed partial class Panel
{
    string section="Home", micPhase="idle", padTicket;
    bool padFinishing, padInvalid, padAborting;
    static readonly string[] sections={"Home","Journal","Personal","Models","Preferences"};
    static readonly string[] symbols={
        "M3 10 V14 M7.5 6 V18 M12 2 V22 M16.5 7 V17 M21 10 V14",
        "M3 11 A9 9 0 1 1 4.5 17 M3 5 V11 H8 M12 7 V12 L15 14",
        "M15 7 A3.5 3.5 0 1 1 8 7 A3.5 3.5 0 1 1 15 7 M3.5 20 C3.5 12 14 11 16 16 M20 11 V17 M17 14 H23",
        "M12 2 L22 7 12 12 2 7 Z M2 12 L12 17 22 12 M2 17 L12 22 22 17",
        "M3 6 H6 M10 6 H21 M3 12 H14 M18 12 H21 M3 18 H8 M12 18 H21 M10 6 A2 2 0 1 1 6 6 A2 2 0 1 1 10 6 M18 12 A2 2 0 1 1 14 12 A2 2 0 1 1 18 12 M12 18 A2 2 0 1 1 8 18 A2 2 0 1 1 12 18"
    };

    void BindStudio()
    {
        Button("Home").Click+=delegate{ClosePage();Get<TextBox>("Pad").Focus();};
        Button("Models").Click+=delegate{ShowModels();};
        Button("Personal").Click+=delegate{LearningPage();};
        Button("PadRecord").Click+=delegate{ClickStudio();};
        Label("MicCaption").MouseLeftButtonUp+=delegate{if(Button("PadRecord").IsEnabled)ClickStudio();};
        var pad=Get<TextBox>("Pad");
        pad.SelectionChanged+=delegate{if(padTicket!=null)padInvalid=true;};
        pad.TextChanged+=delegate{if(padTicket!=null)padInvalid=true;};
        window.StateChanged+=delegate{if(window.WindowState==WindowState.Minimized)CancelStudio();};
        window.IsVisibleChanged+=delegate{if(!window.IsVisible)CancelStudio();};
        Get<StackPanel>("SideBrand").MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){
            if(e.ClickCount==2)ToggleMax();
            else if(e.LeftButton==MouseButtonState.Pressed)window.DragMove();
        };
        var tiles=Get<System.Windows.Controls.Primitives.UniformGrid>("ModelTiles");
        tiles.SizeChanged+=delegate{if(tiles.ActualWidth>0)tiles.Columns=tiles.ActualWidth<600?2:4;};
        var result=Get<DockPanel>("ResultLine");
        result.SizeChanged+=delegate{
            DockPanel.SetDock(Get<StackPanel>("ResultActions"),result.ActualWidth<545?Dock.Bottom:Dock.Right);
        };
        var wave=Get<Canvas>("Wave");
        int[] bars={4,5,9,7,12,8,14,24,15,9,14,21,13,18,38,27,16,24,43,61,37,23,30,19,14,24,34,22,13,20,32,49,38,24,18,10};
        for(int side=0;side<2;side++)for(int i=0;i<bars.Length;i++){
            double h=bars[i];
            double x=2+i*6.1;
            var bar=new Rectangle{Width=3,Height=h,RadiusX=1.5,RadiusY=1.5,
                Fill=Brush("#099675"),Opacity=.15+i*.012+h*.004};
            Canvas.SetLeft(bar,side==0?x:559-x);
            Canvas.SetTop(bar,(94-h)/2);
            wave.Children.Add(bar);
        }
        DrawRail();
        StudioPhase("idle");
    }

    void ShowShell(bool show)
    {
        Get<Border>("SideRail").Visibility=Visible(show);
        Get<StackPanel>("SetupBrand").Visibility=Visible(!show);
        if(!show)CancelStudio();
    }
    void DrawRail()
    {
        string[] labels={P("听写","Dictate","音声入力"),P("历史记录","History","履歴"),
            P("个性化","Personalize","個人設定"),P("模型与服务","Models","モデル"),P("设置","Settings","設定")};
        for(int i=0;i<sections.Length;i++){
            var b=Button(sections[i]);
            var row=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            var art=new Viewbox{Width=19,Height=19,Margin=new Thickness(0,0,12,0),Child=new Path{
                Width=24,Height=24,Data=Geometry.Parse(symbols[i]),StrokeThickness=1.85,
                StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round}};
            row.Children.Add(art);
            row.Children.Add(new TextBlock{Text=labels[i],FontSize=14,VerticalAlignment=VerticalAlignment.Center});
            b.Content=row;
            AutomationProperties.SetName(b,labels[i]);
        }
        Label("HomeTitle").Text=labels[0];
        Label("ModelTitle").Text=P("模型与服务","Models and services","モデルとサービス");
        AutomationProperties.SetName(Button("ExitApp"),P("退出随口写","Quit FewerKeys","こえうちを終了"));
        MarkSection(section);
    }
    void MarkSectionVisibility()
    {
        Get<ScrollViewer>("MainBody").Visibility=Visible(!setup && !welcoming && (section=="Home" || section=="Models"));
    }
    void MarkSection(string id)
    {
        if(id!="Home")CancelStudio();
        section=id;
        foreach(string key in sections){
            var b=Button(key);
            bool selected=id==key;
            b.Background=selected?Brush("#DFF2EB"):Brushes.Transparent;
            b.FontWeight=selected?FontWeights.SemiBold:FontWeights.Normal;
            b.Foreground=Brush(selected?"#036A55":"#435853");
            var row=b.Content as StackPanel;
            if(row!=null)((Path)((Viewbox)row.Children[0]).Child).Stroke=b.Foreground;
            AutomationProperties.SetItemStatus(b,selected?P("已选中","Selected","選択中"):"");
        }
        Get<StackPanel>("DictationPage").Visibility=Visible(id=="Home");
        Get<StackPanel>("ModelPage").Visibility=Visible(id=="Models");
        MarkSectionVisibility();
        if(id=="Home" || id=="Models")Get<ScrollViewer>("MainBody").ScrollToTop();
        if(id!="Models")Get<PasswordBox>("Secret").Clear();
    }
    void ShowModels()
    {
        if(setup || welcoming || lastState==null)return;
        ClosePage();
        MarkSection("Models");
    }
    void ClickStudio()
    {
        if(padTicket!=null){
            if(!padFinishing && !padAborting && micPhase=="recording"){
                padFinishing=true;
                Button("PadRecord").IsEnabled=false;
                Send(new {op="padRecord",action="stop",ticket=padTicket});
            }
            return;
        }
        if(section!="Home" || !window.IsActive || lastState==null || listening || editing!=null ||
            setup || welcoming || Flag(lastState,"busy") || (transfer==null && !Get<StackPanel>("Controls").IsEnabled))return;
        var pad=Get<TextBox>("Pad");
        pad.Focus();
        if(!pad.IsKeyboardFocused)return;
        padTicket=Guid.NewGuid().ToString("N");
        padFinishing=padInvalid=padAborting=false;
        StudioPhase("starting");
        object grant;
        lastState.TryGetValue("grant",out grant);
        Send(new {op="padRecord",action="start",ticket=padTicket,grant=grant});
    }
    void CancelStudio()
    {
        if(padTicket==null || padAborting)return;
        padTarget=false;
        padAborting=padInvalid=true;
        Send(new {op="padRecord",action="cancel",ticket=padTicket});
    }
    void ClearStudio()
    {
        padTicket=null;
        padFinishing=padAborting=padInvalid=false;
        StudioPhase("idle");
    }
    // Reject stale replies even if another recording has since started.
    // A cancelled click may already be in ASR. Never insert or journal its late result.
    bool StudioReply(Map data)
    {
        object token;
        if(!data.TryGetValue("padTicket",out token))return true;
        if(padTicket==null || !Object.Equals(token,padTicket))return false;
        var phase=data["phase"] as string;
        bool terminal=phase=="done" || phase=="error" || phase=="cancelled" || phase=="idle";
        if(padAborting){
            if(terminal){
                ClearStudio();Voice(new Map{{"phase","cancelled"}},false);
            }
            return false;
        }
        if(phase=="recording" && section!="Home"){CancelStudio();return false;}
        if(terminal){
            if(padInvalid)padTarget=false;
            ClearStudio();
        }
        return true;
    }
    void StudioPhase(string phase)
    {
        micPhase=phase;
        bool recording=phase=="recording", starting=phase=="starting";
        bool clicked=recording && padTicket!=null;
        bool loading=VoiceIndicator.IsLoading(phase);
        bool busy=loading || phase=="recognizing" || phase=="editing" || starting;
        var button=Button("PadRecord");
        button.IsEnabled=!busy && (!recording || (clicked && !padFinishing && !padAborting)) &&
            (lastState==null || !Flag(lastState,"busy"));
        button.Background=Brush(recording?"#BB5145":busy?"#478979":"#067962");
        Get<Ellipse>("MicHalo").Fill=Brush(recording?"#FBEAE4":"#D9F2E8");
        Get<Path>("MicIcon").Visibility=Visible(!recording);
        Get<Border>("StopIcon").Visibility=Visible(recording);
        string label=starting?P("正在打开麦克风…","Opening microphone…","マイクを準備中…"):
            clicked?P("点击结束听写","Click to finish","クリックして終了"):
            recording?P("正在录音，再按一次快捷键结束","Recording · press the shortcut again to finish","録音中 · もう一度キーを押して終了"):
            loading?P("正在加载模型…","Loading model…","モデルを読み込み中…"):
            phase=="recognizing"?P("正在转写…","Transcribing…","文字起こし中…"):
            phase=="editing"?P("正在整理文字…","Editing…","文章を整理中…"):
            size=="api"?P("点击听写 · API 整理","Dictate with API editing","クリックして入力 · API 整理"):
            P("点击开始听写","Click to dictate","クリックして音声入力");
        Label("MicCaption").Text=label;
        Label("MicCaption").Cursor=button.IsEnabled?Cursors.Hand:Cursors.Arrow;
        button.ToolTip=label;
        AutomationProperties.SetName(button,label);
    }
    void StudioLevel(int value)
    {
        if(micPhase!="recording" || section!="Home" || !SystemParameters.ClientAreaAnimation)return;
        double v=Math.Max(0,Math.Min(value,100))*.01;
        var bars=Get<Canvas>("Wave").Children;
        for(int i=0;i<bars.Count;i++){
            var item=(Rectangle)bars[i];
            var scale=item.RenderTransform as ScaleTransform;
            if(scale==null || scale.IsFrozen){
                scale=new ScaleTransform(1,1,0,item.Height/2);item.RenderTransform=scale;
            }
            double visible=.09+v*(1.1+.26*Math.Sin(Environment.TickCount*.014+i*.38));
            scale.ScaleY=.46*scale.ScaleY+.54*visible;
        }
    }
}
