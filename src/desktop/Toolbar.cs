using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Vector = System.Windows.Shapes.Path;

internal sealed partial class Panel
{
    const string UndoPath="M9 5 L3 11 9 17 M4 11 H14 C19 11 21 14 21 19";
    const string RetryPath="M20 10 A8 8 0 0 0 6 6 L4 9 M4 4 V9 H9 M4 14 A8 8 0 0 0 18 18 L20 15 M20 20 V15 H15";
    const string CopyPath="M10 8 H19 Q21 8 21 10 V19 Q21 21 19 21 H10 Q8 21 8 19 V10 Q8 8 10 8 Z M15 5 V4 Q15 3 13 3 H5 Q3 3 3 5 V13 Q3 15 5 15";
    const string OriginalPath="M6 3 H14 L19 8 V21 H5 V3 Z M14 3 V8 H19 M9 12 H15 M9 16 H13";
    const string HistoryPath="M3 10 A9 9 0 1 1 4 17 M3 5 V10 H8 M12 7 V12 L15 14";
    const string ClosePath="M6 6 L18 18 M18 6 L6 18";
    const string CheckPath="M4 12 L10 18 20 6";
    const string WarningPath="M12 4 L22 20 H2 Z M12 10 V13 M12 16 V16.2";
    const int NormalSeconds=22, PendingSeconds=35;

    static Button Tool(StackPanel row,string id,string name,string path,Action<Button> click,string color="#E4F4EF")
    {
        var vector=new Vector { Data=Geometry.Parse(path),Stroke=Brush(color),StrokeThickness=1.8,
            StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,
            StrokeLineJoin=PenLineJoin.Round,Width=24,Height=24,Stretch=Stretch.None };
        var bg=new FrameworkElementFactory(typeof(Border));
        bg.SetValue(Border.CornerRadiusProperty,new CornerRadius(10));
        bg.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
        var child=new FrameworkElementFactory(typeof(ContentPresenter));
        child.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Center);
        child.SetValue(FrameworkElement.VerticalAlignmentProperty,VerticalAlignment.Center);
        bg.AppendChild(child);
        var b=new Button { Name=id,Content=vector,Width=39,Height=38,Margin=new Thickness(1,0,1,0),
            Focusable=false,IsTabStop=false,Background=Brushes.Transparent,ToolTip=name,
            Cursor=System.Windows.Input.Cursors.Hand,Template=new ControlTemplate(typeof(Button)){VisualTree=bg} };
        AutomationProperties.SetName(b,name);
        ToolTipService.SetInitialShowDelay(b,800);
        ToolTipService.SetBetweenShowDelay(b,0);
        b.MouseEnter+=delegate{b.Background=Brush("#34564F");};
        b.MouseLeave+=delegate{b.Background=Brushes.Transparent;};
        b.Click+=delegate{click(b);};
        row.Children.Add(b);
        return b;
    }
    static void Flash(Button b,bool ok)
    {
        var icon=(Vector)b.Content;
        icon.Data=Geometry.Parse(ok?CheckPath:WarningPath);
        icon.Stroke=Brush(ok?"#71EBC1":"#FFBC77");
        var timeout=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(1400)};
        var mark=icon.Data;
        timeout.Tick+=delegate{
            timeout.Stop();
            if(icon.Data==mark) {
                icon.Data=Geometry.Parse(b.Name=="Undo"?UndoPath:b.Name=="Original"?OriginalPath:CopyPath);
                icon.Stroke=Brush("#E4F4EF");
            }
        };
        timeout.Start();
    }
    static void Divider(StackPanel row)
    {
        row.Children.Add(new Border{Width=1,Height=19,Margin=new Thickness(4,0,4,0),Background=Brush("#45615A")});
    }
    const string FlagPath="M5 21 V4 Q9 1 13 4 T21 4 V14 Q17 17 13 14 T5 14";
    const string DropChangePath="M3 15 L14 4 Q15 3 16 4 L21 9 Q22 10 21 11 L12 20 H8 Z M8 10 L15 17 M11 20 H21";
    const string DotPath="M6 12 A6 6 0 1 0 18 12 A6 6 0 1 0 6 12";

    static bool SingleWord(string s,string word)
    {
        if(String.IsNullOrEmpty(s) || String.IsNullOrEmpty(word))return false;
        int first=s.IndexOf(word,StringComparison.Ordinal);
        return first>=0 && s.LastIndexOf(word,StringComparison.Ordinal)==first;
    }
    static void Tip(Button b,string hint)
    {
        b.ToolTip=hint;
        AutomationProperties.SetName(b,hint);
    }
    bool ActiveReceipt(Entry item)
    {
        return LearningActive && item!=null && current==item && item==countedEntry &&
               learningTicket!=null && !listening && !exiting;
    }
    void ToggleIssue(Entry item,Button b)
    {
        if(!ActiveReceipt(item))return;
        if(issueMarked){
            if(!learning.UndoFlag(takeScope,takeDay,countedRoute,learnedHit))return;
            issueMarked=false;
        }else{
            learning.Track(takeScope,takeDay,"issue",countedRoute,"flagged",learnedHit?"flaggedHit":null);
            issueMarked=!learning.Failed;
        }
        PaintFlag(b);
        PersonalNotice();
    }
    void PaintFlag(Button b)
    {
        Tip(b,issueMarked?P("撤销这次问题标记 · 未上传","Undo this local flag · nothing sent","問題マークを取り消す・未送信"):
            P("标记这次有问题 · 仅本机，再点可撤销","Flag locally · click again to undo","端末に問題を記録・再度押すと取消"));
        var icon=(Vector)b.Content;
        icon.Data=Geometry.Parse(issueMarked?CheckPath:FlagPath);
        icon.Stroke=Brush(issueMarked?"#71EBC1":"#E4F4EF");
    }
    bool CanSkipTake()
    {
        return !learningSkipped && (lastOutcome=="attempt" || lastOutcome=="bound" ||
            learning.CanUndoSample(learningTicket) || penalizedTake);
    }
    void SkipTake(Entry item)
    {
        if(!ActiveReceipt(item) || !CanSkipTake())return;
        if(correction!=null)correction.Discard();
        if(penalizedTake){
            if(!learning.UndoPenalty(learningTicket,takeScope))return;
            penalizedTake=false;
        }else if(learning.CanUndoSample(learningTicket)){
            if(!learning.UndoSample(learningTicket))return;
        }
        learningSkipped=true;
        learning.Track(takeScope,takeDay,"cancelLearning");
        lastOutcome="discarded";
        PersonalNotice();
    }

    // Only undo attributable changes. Keep the rest of the polished result.
    // ReplaceCurrent validates the target field and the entire old insertion.
    bool UndoCorrection(Entry item,Func<string,bool> replace)
    {
        if(!ActiveReceipt(item) || !learnedHit || correctionUndone || penalizedTake ||
           String.IsNullOrWhiteSpace(beforePersonal) || editing!=null)return false;
        if(correction!=null)correction.Discard();
        bool ok=replace(beforePersonal);
        if(!ok){
            // Offer the version in the panel, without touching subsequent input.
            ShowResult(beforePersonal,item.Raw,null,true,false);
            VoiceStatus(P("无法核实原位置。可在面板复制撤销后的版本。","Could not verify the insertion. Copy the corrected version from the panel.",
                "元の位置を確認できません。画面から取消後の文をコピーできます。"),true);
            lastOutcome="unmatched";PersonalNotice();
            return false;
        }
        if(!learningSkipped && takeScope!=null && appliedRules.Length==1)
            penalizedTake=learning.Penalize(appliedRules,learningTicket)>0;
        correctionUndone=true;
        learning.Track(takeScope,takeDay,"undoCorrection",penalizedTake?"penalized":null);
        lastOutcome="correctionUndo";
        item.Text=beforePersonal;
        if(journal.Items.Contains(item))journal.Save();
        if(padSnapshot!=null){
            padSnapshot=item.Text.Replace("\r\n","\n").Replace("\n","\r\n");
            padEnd=Get<TextBox>("Pad").SelectionStart;
        }
        ShowResult(item.Text,item.Raw,null,false,false);
        VoiceStatus(P("已请求撤销个人纠正，保留其他整理。","Personal correction undo requested. Other edits kept.","個人修正のみ取り消しを要求しました。"),false);
        PersonalNotice();
        return true;
    }
    void PaintDot(Button dot)
    {
        bool issue=lastOutcome=="unsafe" || lastOutcome=="unsupported" || lastOutcome=="unmatched" ||
            lastOutcome=="badTarget" || lastOutcome=="busy" || lastOutcome=="p10Failure";
        bool seen=learning.CanUndoSample(learningTicket) || penalizedTake;
        bool open=lastOutcome=="attempt" || lastOutcome=="bound";
        var color=Brush(learningSkipped?"#9BAFAA":seen?"#71EBC1":issue?"#FFBC77":open?"#80C7FF":"#BECAC7");
        var icon=(Vector)dot.Content;
        icon.Stroke=color;icon.Fill=open?Brushes.Transparent:color;
        string hint=LearningStatus(lastOutcome);
        if(CanSkipTake())hint+="\n"+(penalizedTake?P("点击撤销这次降权","Undo this penalty","優先度の変更を戻す"):
            P("点击取消这次学习，保留文字","Cancel learning for this take. Keep text.","今回の学習を取り消す・文字は保持"));
        Tip(dot,hint);
        dot.Cursor=CanSkipTake()?System.Windows.Input.Cursors.Hand:System.Windows.Input.Cursors.Arrow;
    }
    void RefreshLearningFlag()
    {
        var card=bubble==null?null:bubble.Content as Border;
        var row=card==null?null:card.Child as StackPanel;
        if(row==null)return;
        foreach(var b in row.Children.OfType<Button>()){
            if(b.Name!="Issue" && b.Name!="LearningDot" && b.Name!="UndoCorrection")continue;
            if(!ActiveReceipt(current)){b.Visibility=Visibility.Collapsed;continue;}
            if(b.Name=="Issue")PaintFlag(b);
            if(b.Name=="LearningDot")PaintDot(b);
            if(b.Name=="UndoCorrection"){
                b.IsEnabled=!correctionUndone && !penalizedTake;
                b.Opacity=b.IsEnabled?1:.4;
            }
        }
    }
    Border Toolbar(Entry item,bool failed)
    {
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        Button original=null;
        var undo=Tool(row,"Undo",P("恢复原文","Restore original","原文に戻す"),UndoPath,delegate(Button b){
            bool ok=Restore();Flash(b,ok);
            if(ok) {b.IsEnabled=false;b.Opacity=0.6;}
            else ((Vector)original.Content).Stroke=Brush("#FFBC77");
        });
        if(item.Pending || item.Raw==item.Text) {
            undo.IsEnabled=false;undo.Opacity=0.32;
        }
        Tool(row,"Retry",P("重新整理","Rewrite","再整理"),RetryPath,delegate{Rewrite(item,true);},failed?"#FFBC77":"#77E6BB");
        Divider(row);
        Tool(row,"Copy",P("复制结果","Copy result","結果をコピー"),CopyPath,
            delegate(Button b){ Flash(b,CopyText(item.Text,"结果")); },item.Pending?"#FFBC77":"#E4F4EF");
        original=Tool(row,"Original",P("复制原文","Copy original","原文をコピー"),OriginalPath,
            delegate(Button b){Flash(b,CopyText(item.Raw,"原文"));});
        if(LearningActive && item==countedEntry){
            if(learnedHit && !item.Pending)
                Tool(row,"UndoCorrection",P("只撤销本次个人纠正，保留 AI 整理","Undo personal correction only","今回の個人修正だけ取り消す"),
                    DropChangePath,delegate(Button b){
                        if(!UndoCorrection(item,ReplaceCurrent)){
                            Tip(b,P("原位置已改变，请在面板复制","Check the panel for a copy","画面からコピーしてください"));
                            var icon=(Vector)b.Content;
                            icon.Data=Geometry.Parse(WarningPath);
                            icon.Stroke=Brush("#FFBC77");
                        }else if(item.Raw==item.Text){undo.IsEnabled=false;undo.Opacity=.32;}
                    },"#71EBC1");
            var dot=Tool(row,"LearningDot","",DotPath,delegate{SkipTake(item);});
            dot.Width=28;PaintDot(dot);
            var flag=Tool(row,"Issue","",FlagPath,delegate(Button b){ToggleIssue(item,b);});
            PaintFlag(flag);
        }
        Tool(row,"Recent",P("历史记录","History","履歴"),HistoryPath,delegate{HideBubble();Open();History();});
        Divider(row);
        Tool(row,"Dismiss",P("关闭浮窗","Dismiss","閉じる"),ClosePath,delegate{HideBubble();},"#A8C2BB");
        return new Border{Background=Brush("#142E28"),BorderBrush=Brush("#38584F"),BorderThickness=new Thickness(1),
            Padding=new Thickness(6,5,6,5),CornerRadius=new CornerRadius(19),Child=row};
    }
    void HideBubble()
    {
        fade.Stop();
        if(edgeHint)StopHint();
        if(bubble!=null){bubble.Close();bubble=null;}
    }
    void Bubble(bool failed=false)
    {
        HideBubble(); if(current==null)return;
        var work=Forms.Screen.FromHandle(GetForegroundWindow()).WorkingArea;
        var src=PresentationSource.FromVisual(window);
        var m=src==null?Matrix.Identity:src.CompositionTarget.TransformFromDevice;
        var card=Toolbar(current,failed);
        card.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
        var popup=new Window{ShowActivated=false,Topmost=true,ShowInTaskbar=false,Focusable=false,
            WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,AllowsTransparency=true,
            Background=Brushes.Transparent,Content=card,Width=card.DesiredSize.Width,Height=card.DesiredSize.Height,
            UseLayoutRounding=true,WindowStartupLocation=WindowStartupLocation.Manual};
        bubble=popup;
        RefreshLearningFlag();
        popup.SourceInitialized+=delegate{
            var w=new WindowInteropHelper(popup).Handle;
            SetWindowLong(w,-20,GetWindowLong(w,-20)|0x08000080);
            HwndSource.FromHwnd(w).AddHook(KeepFocus);
        };
        popup.Left=(work.Left+work.Width/2.0)*m.M11-popup.Width/2;
        popup.Top=work.Bottom*m.M22-popup.Height-36;
        popup.MouseEnter+=delegate{fade.Stop();};
        popup.MouseLeave+=delegate{if(bubble==popup)fade.Start();};
        fade.Interval=TimeSpan.FromSeconds(current.Pending||failed?PendingSeconds:NormalSeconds);
        popup.Show();
        if(!popup.IsMouseOver)fade.Start();
    }
    static IntPtr KeepFocus(IntPtr hwnd,int msg,IntPtr wp,IntPtr lp,ref bool handled)
    {
        if(msg!=0x0021)return IntPtr.Zero; // WM_MOUSEACTIVATE
        handled=true;return new IntPtr(3); // MA_NOACTIVATE, still deliver the click
    }
}
