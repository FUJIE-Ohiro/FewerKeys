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
