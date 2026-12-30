// Stand-ins for the UIA client. Only one private, invisible WPF TextBox
// is exposed. This executable has no API to query desktop focus.
using System;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Windows.Controls;
using System.Windows.Threading;
using EndPoint = System.Windows.Automation.Text.TextPatternRangeEndpoint;

internal sealed partial class Delivery
{
    readonly uint process=7,windowProcess=7;
    readonly IntPtr control=new IntPtr(1);
    readonly Task<int[]> initial=Task.FromResult(new[]{7,1});
    internal static bool SameField(int[] x,int[] y) {return x.SequenceEqual(y);}
    internal bool Matches() {return Editor.Focused;}
    internal static bool SafeInline(string value) {return !String.IsNullOrWhiteSpace(value);}
    static int GetWindowLongW(IntPtr hwnd,int index) {return 0;}
    static bool IsWindowEnabled(IntPtr hwnd) {return true;}
    static IntPtr OpenProcess(uint rights,bool inherit,uint pid) {return new IntPtr(1);}
    static bool CloseHandle(IntPtr handle) {return true;}
    static bool QueryFullProcessImageNameW(IntPtr h,uint flags,StringBuilder path,ref int length)
    {
        path.Append(Editor.Path);length=path.Length;return true;
    }
}

internal class AutomationElement
{
    internal static readonly AutomationElement FocusedElement=new AutomationElement();
    internal static readonly object IsPasswordProperty=new object(), HasKeyboardFocusProperty=new object(),
        IsEnabledProperty=new object();
    internal AutomationElement Current {get {return this;}}
    internal int ProcessId=7,NativeWindowHandle=1;
    internal bool HasKeyboardFocus {get {return Editor.Focused;}}
    internal bool IsEnabled=true;
    internal ControlType ControlType=ControlType.Edit;
    internal int[] GetRuntimeId() {return new[]{7,Editor.Id};}
    internal object GetCurrentPropertyValue(object key,bool failClosed) {return Editor.Password;}
    internal bool TryGetCurrentPattern(object key,out object value)
    {
        value=key==TextPattern.Pattern && !Editor.Unsupported ? new TextPattern() : null;
        if(key==ValuePattern.Pattern && Editor.HasValue)value=new ValuePattern();
        return value!=null;
    }
}

internal class ValuePattern
{
    internal static readonly object Pattern=new object();
    internal ValuePattern Current {get {return this;}}
    internal bool IsReadOnly {get {return Editor.ReadOnly;}}
}

internal static class Automation
{
    internal static volatile AutomationEventHandler Changed;
    internal static volatile AutomationPropertyChangedEventHandler Lost;
    internal static void AddAutomationPropertyChangedEventHandler(AutomationElement item,TreeScope scope,
        AutomationPropertyChangedEventHandler handler,params object[] properties)
    {
        if(scope!=TreeScope.Element || Lost!=null)throw new InvalidOperationException();
        Lost=handler;
    }
    internal static void RemoveAutomationPropertyChangedEventHandler(AutomationElement item,
        AutomationPropertyChangedEventHandler handler) {Lost=null;}
    internal static void AddAutomationEventHandler(object key,AutomationElement item,TreeScope scope,
        AutomationEventHandler handler)
    {
        if(scope!=TreeScope.Element || Changed!=null)throw new InvalidOperationException();
        Changed=handler;
    }
    internal static void RemoveAutomationEventHandler(object key,AutomationElement item,
        AutomationEventHandler handler) {Changed=null;}
}

internal class TextPattern
{
    internal static readonly object MixedAttributeValue=new object();
    internal static readonly object Pattern=new object(), TextChangedEvent=new object(), IsReadOnlyAttribute=new object();
    internal TextPatternRange[] GetSelection()
    {
        return Editor.Box.Dispatcher.Invoke(()=>new[]{
            new TextPatternRange(Editor.Box.SelectionStart,Editor.Box.SelectionStart+Editor.Box.SelectionLength)
        });
    }
}

internal class TextPatternRange
{
    int left,end;
    readonly bool original=!Editor.Expanded;
    int right {
        get {
            if(Editor.Trimmed && end==7)return 6;
            if(original && Editor.Expanded && (end==7 || (Editor.InnerGrew && end==6)))return end+1;
            return end;
        }
        set {end=value;}
    }
    internal TextPatternRange(int start,int end){left=start;right=end;}
    internal TextPatternRange Clone(){return new TextPatternRange(left,right);}
    internal bool Compare(TextPatternRange other){return left==other.left && right==other.right && !Editor.Stale;}
    int Edge(EndPoint edge){return edge==EndPoint.Start?left:right;}
    internal int CompareEndpoints(EndPoint edge,TextPatternRange other,EndPoint end){return Edge(edge)-other.Edge(end);}
    internal int MoveEndpointByUnit(EndPoint edge,TextUnit unit,int n)
    {
        if(edge==EndPoint.End && n==1024){
            int move=Editor.Box.Dispatcher.Invoke(()=>Editor.Box.Text.Length)-right;
            right+=move;
            return move;
        }
        if(edge==EndPoint.Start)left+=n;else right+=n;
        return n;
    }
    internal object GetAttributeValue(object key){return Editor.ReadOnly;}
    internal string GetText(int cap)
    {
        if(Thread.CurrentThread.GetApartmentState()!=ApartmentState.MTA ||
           left!=2 || right!=(Editor.Trimmed?6:7) || cap<5 || cap>40)Editor.InvalidRead=true;
        string value=Editor.Box.Dispatcher.Invoke(delegate {
            Editor.Reads++;
            return Editor.Box.Text.Substring(left,Math.Min(right-left,cap));
        });
        if(Editor.Reads==3 && !Editor.AllowReturn.WaitOne(4000))throw new TimeoutException();
        return value;
    }
}

internal static class Editor
{
    internal const string Path=@"C:\Apps\UnknownClient.exe", Original="这句测试。";
    internal static bool Focused=true; // Also stands in for pad focus in the stalled-provider test.
    internal static volatile bool Password,ReadOnly,Stale,InvalidRead,Unsupported,HasValue,Trimmed;
    internal static volatile bool Expanded,InnerGrew;
    internal static volatile int Id=1,Reads;
    internal static readonly TextBox Box=new TextBox();
    internal static readonly ManualResetEvent AllowReturn=new ManualResetEvent(true);
    static readonly CorrectionWatch Watch=new CorrectionWatch(Box.Dispatcher);
    static int checks,calls;
    static string result,signals;
    static void Signal(string code)
    {
        Box.Dispatcher.VerifyAccess();
        signals+=code+" ";
    }

    static void Pump(int milliseconds,Func<bool> until=null)
    {
        var frame=new DispatcherFrame();
        var elapsed=System.Diagnostics.Stopwatch.StartNew();
        var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(10) };
        timer.Tick+=delegate {
            if(elapsed.ElapsedMilliseconds>=milliseconds || (until!=null && until())){
                timer.Stop();frame.Continue=false;
            }
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
        if(until!=null && !until())throw new TimeoutException("UIA fixture");
    }

    static void Accepted(string value)
    {
        Box.Dispatcher.VerifyAccess();
        result=value;
        calls++;
    }

    static void Start(string path=Path,string printed=Original)
    {
        Watch.Stop();
        Reads=calls=0;
        result=null;
        signals="";
        Box.Text="前文"+Original+"后文";
        Box.Select(7,0);
        Watch.External(new Delivery(),path,printed,Accepted,Signal);
    }

    static void Edit(int index=4,int count=2,string value="校对")
    {
        Box.Select(index,count);
        Box.SelectedText=value;
        Box.Select(index+value.Length,0);
    }

    static void Check(string name,int reads,string expected=null,string outcomes=null)
    {
        Pump(300);
        if(InvalidRead || result!=expected || calls!=(expected==null?0:1) || Reads!=reads ||
           signals.Trim()!=(outcomes??(expected==null?"bound unstable":"bound edited")) ||
           Automation.Changed!=null || Automation.Lost!=null)
            throw new InvalidOperationException(name+" reads="+Reads+" callbacks="+calls+" signals="+signals);
        checks++;
    }

    static void Bound()
    {
        Start();
        Pump(650,()=>Reads==1);
        Pump(50);
        if(Reads!=1 || Automation.Changed==null || Automation.Lost==null)
            throw new InvalidOperationException("Missing editor binding or unprompted read");
    }

    static void Hang()
    {
        Bound();
        AllowReturn.Reset();
        Edit();
        Pump(550,()=>Reads==3);
    }

    [STAThread]
    static int Main()
    {
        try {
            Box.TextChanged+=delegate {
                var handler=Automation.Changed;
                if(handler!=null)handler(null,null);
            };
            Start(@"C:\Other\UnknownClient.exe"); Check("same name in different folder",0,null,"lost");
            Start(@"C:\Apps\1Password.exe"); Check("disallowed application",0,null,"unsafe");
            Password=true; Start(); Check("password",0,null,"unsafe"); Password=false;
            ReadOnly=true; Start(); Check("read only",0,null,"unsafe"); ReadOnly=false;
            Id=2; Start(); Check("wrong editor before binding",0,null,"unsafe"); Id=1;
            Start(Path,"这句有误。"); Check("initial mismatch",1,null,"unmatched");
            Unsupported=true; Start(); Check("no safe interface",0,null,"unsupported"); Unsupported=false;
            Start(); Box.Select(2,5); Check("selection instead of caret",0,null,"unsupported");
            Start(Path,"太短"); Check("short text",0,null,"unsupported");
            HasValue=true;
            Bound(); Edit(); Check("both text and value supported",3,"这句校对。");
            HasValue=false;
            Bound(); Edit(); Check("confirmed",3,"这句校对。");
            Bound(); Edit(6,1,"."); Check("trailing replacement",3,"这句测试.");
            Bound(); Trimmed=true; Edit(6,1,""); Check("deleted period",3,"这句测试"); Trimmed=false;
            Bound(); Edit(4,3,"说法！"); Check("unanchored tail",2);
            Bound(); Edit(); Edit(4,2,"测试"); Check("undone",2);
            Bound(); Edit(7,0,"续"); Check("continuation",1,null,"bound continued");
            Bound(); Edit(); Edit(7,0,"继续写"); Check("unverified correction then continuation",1,null,"bound continued");
            Bound(); Edit(7,0,"续"); Stale=true; Check("stale continuation",1); Stale=false;
            Bound(); Edit(8,0,"续"); Check("suffix edit outside original",1);
            Bound(); Edit(7,0,"续"); Watch.Stop(); Check("cancel mid-append",1,null,"bound lost");
            Bound(); Edit(7,0,"续"); Expanded=true;
            Check("provider expanded outer anchor",1,null,"bound continued"); Expanded=false;
            Bound(); Edit(7,0,"续"); Expanded=InnerGrew=true;
            Check("provider expanded both anchors",1); Expanded=InnerGrew=false;
            Bound(); Edit(7,0,"续"); Expanded=InnerGrew=true; Box.Select(5,0);
            Check("provider grew and caret moved back",1); Expanded=InnerGrew=false;
            Bound(); Edit(); Stale=true; Check("lost anchors",1); Stale=false;
            Bound(); Edit(); Id=2; Check("editor replaced",1,null,"bound unsafe"); Id=1;
            Bound(); Edit(); Password=true; Check("now password",1,null,"bound unsafe"); Password=false;
            Bound(); Edit(); Automation.Lost(null,null); Check("transient focus change",1,null,"bound lost");
            Bound(); Edit(); Watch.Stop(); Check("cancelled",1,null,"bound lost");
            Bound(); Edit(); Watch.Discard(); Check("revoked",1,null,"bound");
            Bound(); Pump(850); Check("no changes, no repeated reads",1,null,"bound quiet");

            // Stall on the last provider read. The UI still processes focus,
            // timeout and the subsequent opted-in local pad independently.
            Hang(); Focused=false; Pump(160); Focused=true; AllowReturn.Set();
            Check("lost HWND while provider blocked",3,null,"bound lost");
            Hang(); Pump(850); AllowReturn.Set(); Check("expired while provider blocked",3);
            Hang();
            Watch.External(new Delivery(),Path,Original,Accepted,Signal);
            Pump(150);
            if(Reads!=3)throw new InvalidOperationException("parallel provider access");
            var pad=new TextBox {Text=Original};
            pad.Select(5,0);
            Watch.Pad(pad,0,5,Original,Accepted,Signal);
            pad.Select(4,1);pad.SelectedText="";pad.Select(4,0);
            Pump(170);
            AllowReturn.Set();
            Check("new pad after stalled read",3,"这句测试","bound lost busy bound edited");
            Bound(); Edit(); Check("worker released",3,"这句校对。");
            Console.WriteLine(checks);
            return 0;
        } catch(Exception error) {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
