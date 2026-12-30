// A real WPF TextBox with no window, keyboard, native editor or clipboard.
using System;
using System.Windows.Controls;
using System.Windows.Threading;

internal static class WatchFixture
{
    internal static bool Focused=true;
    const string Original="这句测试。";
    static readonly TextBox Box=new TextBox();
    static readonly Dispatcher UI=Dispatcher.CurrentDispatcher;
    static readonly CorrectionWatch Watch=new CorrectionWatch(UI);
    static int checks, calls;
    static string result, signals;
    static void Signal(string key)
    {
        UI.VerifyAccess();
        signals+=key+" ";
    }

    static void Pump(int milliseconds)
    {
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick+=delegate {timer.Stop();frame.Continue=false;};
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    static void Start(string printed=Original)
    {
        Watch.Stop();
        Focused=true;
        Box.IsReadOnly=false;
        Box.Text="前文"+Original+"后文";
        Box.Select(2+Original.Length,0);
        calls=0;
        result=null;
        signals="";
        Watch.Pad(Box,2,Original.Length,printed,delegate(string value){
            UI.VerifyAccess();
            result=value;
            calls++;
        },Signal);
    }

    static void Edit(int start,int count,string value)
    {
        Box.Select(start,count);
        Box.SelectedText=value;
        Box.Select(start+value.Length,0);
    }

    static void Check(string name,string expected=null,string outcomes=null)
    {
        Pump(180);
        if(result!=expected || calls!=(expected==null?0:1) ||
            signals.Trim()!=(outcomes??(expected==null?"bound unstable":"bound edited")))
            throw new InvalidOperationException("Unexpected callback for "+name+" / "+signals);
        checks++;
    }

    [STAThread]
    static int Main()
    {
        try {
            CorrectionWatch.SelfTest();
            Start(); Edit(6,1,""); Check("trailing punctuation","这句测试");
            Edit(3,1,"次"); Check("no second callback","这句测试");
            Start(); Edit(4,2,"校对"); Check("internal replacement","这句校对。");
            Start(); Edit(4,0,"再"); Edit(5,1,"试"); Check("merged edits","这句再试试。");
            Start(); Edit(2,0,"别"); Check("prepend");
            Start(); Edit(7,0,"追加"); Check("append",null,"bound continued");
            Start(); Edit(4,2,"校对"); Edit(7,0,"续"); Edit(8,0,"写");
            Check("keep only original interior correction after typing","这句校对。");
            Start(); Edit(4,2,"核对下"); Edit(8,0,"继续下一段");
            Check("changed width before typing","这句核对下。");
            Start(); Edit(4,2,"校对"); Edit(7,0,"续写"); Edit(7,1,"继");
            Check("ignore edit inside continuation","这句校对。");
            Start(); Edit(6,1,""); Edit(6,0,"继续写"); Check("ambiguous punctuation at boundary",null,"bound continued");
            Start(); Edit(4,2,"校对"); Edit(7,0,"继续写"); Edit(6,2,""); Check("delete across boundary");
            Start(); Edit(4,2,"校对"); Edit(7,0,"继续写");
            Box.RaiseEvent(new TextChangedEventArgs(TextBox.TextChangedEvent,UndoAction.Undo));
            Check("undo after continuation");
            Start(); Edit(4,2,"校对"); Edit(7,0,"继续写"); Edit(7,3,""); Check("withdraw continuation");
            Start(); Edit(4,2,"校对"); Edit(7,0,"继续写"); Watch.Discard(); Check("discard after continuation",null,"bound");
            Start(); Edit(4,2,"校对"); Edit(7,0,"继续写"); Focused=false; Check("blur after continuation",null,"bound lost");
            Start(); Edit(4,2,"校对"); Edit(4,2,"测试"); Edit(7,0,"继续写");
            Check("reverted correction before continuation",null,"bound continued");
            Start(); Edit(2,5,"其他"); Check("replace all");
            Start(); Edit(2,5,""); Check("delete all");
            Start(); Edit(1,2,""); Check("cross left");
            Start(); Edit(6,2,""); Check("cross right");
            Start(); Edit(4,2,"校对"); Edit(4,2,"测试"); Check("no net change");
            // Programmatic SelectedText changes have no undo stack on an
            // unattached control. Raise the editor's explicit undo event.
            Start(); Edit(4,1,"校");
            Box.RaiseEvent(new TextChangedEventArgs(TextBox.TextChangedEvent,UndoAction.Undo));
            Check("undo event");
            Start(); Edit(4,1,"校"); Watch.Stop(); Watch.Stop(); Check("cancel",null,"bound lost");
            Start(); Edit(4,1,"校"); Focused=false; Check("focus lost",null,"bound lost");
            Start(); Edit(4,1,"校"); Box.IsReadOnly=true; Check("read-only",null,"bound lost");
            Start("另句测试。"); Edit(4,1,"校"); Check("initial mismatch",null,"unmatched");
            Start(); Edit(4,1,"校"); Watch.Pad(Box,2,5,Original,delegate {calls++;}); Check("new sentence",null,"bound lost");
            Start(); Pump(850); Edit(4,1,"校"); Check("expired",null,"bound quiet");
            Start(); Edit(4,1,"校"); Watch.Discard(); Check("revoked",null,"bound");
            Start("x");Check("too short",null,"unsupported");
            Start(); Edit(4,1,"校"); Box.Select(1,0);Check("caret crossed boundary");
            Watch.Stop();
            Console.WriteLine(checks);
            return 0;
        } catch(Exception error) {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
