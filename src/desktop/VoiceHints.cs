using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Automation;

internal sealed partial class Panel
{
    DispatcherTimer hintTimer;
    Window hint;
    CheckBox loadToggle,edgeToggle;
    bool edgeHint,loadDismissed;
    int edgeTipCount;
    readonly System.Diagnostics.Stopwatch edgeCooldown=new System.Diagnostics.Stopwatch();

    void StopHint()
    {
        if(hintTimer!=null){hintTimer.Stop();hintTimer=null;}
        if(hint!=null){hint.Close();hint=null;}
        edgeHint=false;
    }

    void SaveTipChoice(bool edge,bool hide)
    {
        if(edge) {
            journal.HideEdgeTip=hide;
            if(!hide){edgeTipCount=0;edgeCooldown.Reset();}
        } else journal.HideLoadTip=hide;
        var toggle=edge?edgeToggle:loadToggle;
        if(toggle!=null)toggle.IsChecked=!hide;
        journal.Preferences();
        if(hide && edge==edgeHint)StopHint();
    }

    void DismissHint(bool edge,bool always)
    {
        if(!edge)loadDismissed=true;
        StopHint();
        if(always)SaveTipChoice(edge,true);
    }

    Button HintButton(string text,string name,Action action)
    {
        var b=new Button {Content=text,Focusable=false,IsTabStop=false,FontSize=13,
            BorderThickness=new Thickness(0),Foreground=Brush("#91EDD0"),
            Background=Brushes.Transparent,Cursor=System.Windows.Input.Cursors.Hand,
            Padding=new Thickness(5,3,5,3),MinHeight=26};
        var bg=new FrameworkElementFactory(typeof(Border));
        bg.SetValue(Border.CornerRadiusProperty,new CornerRadius(6));
        bg.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
        bg.SetValue(Border.PaddingProperty,new Thickness(6,3,6,3));
        bg.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        b.Template=new ControlTemplate(typeof(Button)){VisualTree=bg};
        AutomationProperties.SetName(b,name);
        b.MouseEnter+=delegate {b.Background=Brush("#396159");};
        b.MouseLeave+=delegate {b.Background=Brushes.Transparent;};
        b.Click+=delegate {action();};
        return b;
    }

    Border HintCard(string kind,bool edge)
    {
        string title,body;
        if(!edge) {
            title=kind=="loadingSpeech"?
                P("正在加载语音模型","Loading speech model","音声モデルを読み込み中"):
                P("正在加载整理模型","Loading editing model","文章整理モデルを読み込み中");
            body=P("久未使用时，加载会慢一些。无需重录。",
                "After a break or on first use, this can take longer. No need to record again.",
                "初回やしばらく使わなかった後は、通常より時間がかかります。録り直す必要はありません。");
        } else if(kind=="start") {
            title=P("开头可能没录全","The start may be cut off","冒頭が欠けた可能性があります");
            body=P("下次按下录音键后，等 1 秒再说话。",
                "Check the first words. Next time, wait 1 second before speaking.",
                "冒頭をご確認ください。次は録音キーを押してから1秒待って話してください。");
        } else if(kind=="end") {
            title=P("结尾可能没录全","The end may be cut off","末尾が欠けた可能性があります");
            body=P("下次说完后，等 1 秒再结束录音。",
                "Check the last words. Next time, wait 1 second after speaking before you stop.",
                "末尾をご確認ください。次は話し終えてから1秒待って録音を止めてください。");
        } else {
            title=P("首尾可能没录全","Check the start and end","冒頭と末尾をご確認ください");
            body=P("按键后等 1 秒再说，说完再等 1 秒结束。",
                "Some words may be missing. Wait 1 second before speaking and 1 second before stopping.",
                "録音の冒頭と末尾が欠けたかもしれません。話す前と話し終えた後に1秒ずつ間を空けてください。");
        }
        var stack=new StackPanel();
        var top=new DockPanel();
        var x=HintButton("×",P("关闭本次提示","Dismiss","閉じる"),delegate{DismissHint(edge,false);});
        x.FontSize=19;x.Width=28;x.Foreground=Brush("#D0E8E1");
        DockPanel.SetDock(x,Dock.Right);top.Children.Add(x);
        top.Children.Add(new TextBlock{Text=title,FontWeight=FontWeights.SemiBold,FontSize=15,
            TextWrapping=TextWrapping.Wrap,Foreground=Brush("#FFDA95"),VerticalAlignment=VerticalAlignment.Center});
        stack.Children.Add(top);
        stack.Children.Add(new TextBlock{Text=body,FontSize=13,TextWrapping=TextWrapping.Wrap,
            Foreground=Brush("#EFF9F5"),LineHeight=20,Margin=new Thickness(0,3,2,4)});
        var skip=P("以后不再提醒","Don’t show again","今後は表示しない");
        var off=HintButton(skip,skip,delegate{DismissHint(edge,true);});
        off.HorizontalAlignment=HorizontalAlignment.Right;
        stack.Children.Add(off);
        return new Border {Background=Brush("#142E28"),BorderBrush=Brush("#45655D"),BorderThickness=new Thickness(1),
            Width=320,Padding=new Thickness(15,8,10,8),CornerRadius=new CornerRadius(15),Child=stack};
    }

    void ShowHint(string kind,bool edge,Rect anchor)
    {
        var card=HintCard(kind,edge);
        card.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
        var popup=new Window {ShowActivated=false,Topmost=true,ShowInTaskbar=false,Focusable=false,
            WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,
            Background=Brushes.Transparent,Content=card,Width=card.DesiredSize.Width,Height=card.DesiredSize.Height,
            UseLayoutRounding=true,WindowStartupLocation=WindowStartupLocation.Manual};
        popup.SourceInitialized+=delegate{
            var w=new WindowInteropHelper(popup).Handle;
            SetWindowLong(w,-20,GetWindowLong(w,-20)|0x08000080);
            HwndSource.FromHwnd(w).AddHook(KeepFocus);
        };
        popup.Left=anchor.Left+(anchor.Width-popup.Width)/2;
        popup.Top=anchor.Top-popup.Height-9;
        hint=popup;edgeHint=edge;
        popup.Show();
    }

    void UpdateHints(string phase,string risk)
    {
        StopHint();
        if(phase=="recording" || phase=="done" || phase=="cancelled" || phase=="error")
            loadDismissed=false;
        if(journal==null)return;
        if(VoiceIndicator.IsLoading(phase) && !loadDismissed && !journal.HideLoadTip) {
            // Never flash a card if preload finishes while the person is speaking.
            var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(700)};
            timer.Tick+=delegate {
                timer.Stop();
                if(hintTimer!=timer || exiting || journal.HideLoadTip)return;
                ShowHint(phase,false,indicator.Bounds);
            };
            hintTimer=timer;timer.Start();
        } else if((phase=="done" || phase=="error") && bubble!=null &&
            (risk=="start" || risk=="end" || risk=="both") && !journal.HideEdgeTip &&
            edgeTipCount<2 && (!edgeCooldown.IsRunning || edgeCooldown.Elapsed.TotalMinutes>=10)) {
            edgeTipCount++;edgeCooldown.Restart();
            ShowHint(risk,true,new Rect(bubble.Left,bubble.Top,bubble.Width,bubble.Height));
            var timer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(9)};
            timer.Tick+=delegate {if(hintTimer==timer && hint!=null && !hint.IsMouseOver)StopHint();};
            hintTimer=timer;timer.Start();
        }
    }
}
