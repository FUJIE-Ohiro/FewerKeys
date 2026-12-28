using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Principal;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Windows.Threading;
using Map = System.Collections.Generic.Dictionary<string,object>;

internal sealed class Delivery
{
    [StructLayout(LayoutKind.Sequential)]
    struct Focus { public int size, flags; public IntPtr active, focus, capture, menu, move, caret; public int x,y,r,b; }
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(int thread, ref Focus info);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [StructLayout(LayoutKind.Explicit,Size=40)]
    internal struct Input {
        [FieldOffset(0)] public int type;
        [FieldOffset(8)] public ushort code;
        [FieldOffset(10)] public ushort scan;
        [FieldOffset(12)] public int flags;
        public Input(ushort key,bool up) { type=1;code=key;scan=0;flags=up?2:0; }
        public Input(char unit,bool up) { type=1;code=0;scan=unit;flags=up?6:4; }
    }
    [DllImport("user32.dll")] static extern uint SendInput(uint count, Input[] keys, int size);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,StringBuilder name,int size);
    [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr hwnd,int index);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr hwnd);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint rights,bool inherit,uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr process,uint rights,out IntPtr token);
    [DllImport("advapi32.dll")] static extern bool GetTokenInformation(IntPtr token,int kind,IntPtr buffer,int size,out int length);
    readonly IntPtr window, control;
    readonly uint process;
    internal bool Typed { get; private set; }

    // Compare mandatory integrity labels. Never elevate or change tokens.
    static string Integrity(uint pid)
    {
        IntPtr processHandle=OpenProcess(0x1000,false,pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if(processHandle==IntPtr.Zero)return null;
        IntPtr token=IntPtr.Zero, buffer=IntPtr.Zero;
        try {
            if(!OpenProcessToken(processHandle,8,out token))return null; // TOKEN_QUERY
            int size;
            GetTokenInformation(token,25,IntPtr.Zero,0,out size); // TokenIntegrityLevel
            if(size<IntPtr.Size || size>1024)return null;
            buffer=Marshal.AllocHGlobal(size);
            if(!GetTokenInformation(token,25,buffer,size,out size))return null;
            return new SecurityIdentifier(Marshal.ReadIntPtr(buffer)).Value;
        } finally {
            if(buffer!=IntPtr.Zero)Marshal.FreeHGlobal(buffer);
            if(token!=IntPtr.Zero)CloseHandle(token);
            CloseHandle(processHandle);
        }
    }
    bool SameLevel()
    {
        uint owner;
        if(process==0 || GetWindowThreadProcessId(window,out owner)==0 || owner!=process)return false;
        string level=Integrity(process);
        using(var self=System.Diagnostics.Process.GetCurrentProcess())
            return level!=null && level==Integrity((uint)self.Id);
    }

    // A metadata snapshot at recording start and another before fallback.
    // No event subscription, field contents or names.
    Task<int[]> initial;
    static int sampling;
    Task<int[]> Sample()
    {
        if(Interlocked.CompareExchange(ref sampling,1,0)!=0)return null;
        return Task.Run<int[]>(delegate {
            try {
                if(!Matches() || !IsWindowEnabled(control))return new int[0];
                var cls=new StringBuilder(256);
                if(GetClassName(control,cls,cls.Capacity)==0)return null;
                string name=cls.ToString();
                if(name.Equals("Edit",StringComparison.OrdinalIgnoreCase) ||
                   name.StartsWith("RichEdit",StringComparison.OrdinalIgnoreCase)){
                    int style=GetWindowLongW(control,-16);
                    return style!=0 && (style & 0x820)==0 ? new[]{0} : new int[0]; // password/read-only
                }
                // Shared HWNDs (browser or WPF) need the same editable UIA element.
                var item=AutomationElement.FocusedElement;
                object value;
                if(item==null || item.Current.ProcessId!=process || !item.Current.HasKeyboardFocus)return null;
                if(item.Current.IsPassword || !item.Current.IsEnabled)return new int[0];
                if((item.Current.ControlType!=ControlType.Edit && item.Current.ControlType!=ControlType.Document) ||
                   !item.TryGetCurrentPattern(ValuePattern.Pattern,out value))return null;
                if(((ValuePattern)value).Current.IsReadOnly)return new int[0];
                int[] id=item.GetRuntimeId();
                return id!=null && id.Length>1 && Matches() ? id : null;
            } catch {return null;}
            finally {Interlocked.Exchange(ref sampling,0);}
        });
    }
    internal void StartCheck()
    {
        if(Matches())initial=Sample();
    }
    internal bool SameHandles(Delivery other)
    {
        return other!=null && window==other.window && control==other.control && process==other.process;
    }
    static bool ModifierDown()
    {
        return new[]{0x10,0x11,0x12,0x5b,0x5c,1,2,4,5,6}.Any(k=>GetAsyncKeyState(k)<0);
    }
    internal static bool PlainClipboard(string[] formats)
    {
        return formats.All(f=>f=="UnicodeText" || f=="Text" || f=="OEMText" ||
            f=="Locale" || f=="System.String" || f=="DataObject" || f=="Ole Private Data" ||
            f=="ExcludeClipboardContentFromMonitorProcessing");
    }
    internal static bool SameField(int[] before,int[] after)
    {
        return before!=null && after!=null && before.Length>0 && before.SequenceEqual(after);
    }
    internal static bool SafeInline(string text)
    {
        return !String.IsNullOrWhiteSpace(text) && text.Length<=4096 &&
            !text.Any(ch=>Char.IsControl(ch) || ch=='\u2028' || ch=='\u2029');
    }
    bool FieldUnchanged(bool requireKnown)
    {
        // Unknown controls retain the original HWND-based paste. They cannot
        // opt into automatic typing. A known unsafe field always vetoes input.
        if(initial==null || !initial.IsCompleted || initial.Result==null)return !requireKnown;
        if(initial.Result.Length==0)return false;
        var current=Sample();
        return current!=null && current.Wait(100) && SameField(initial.Result,current.Result);
    }

    internal static bool TryTypeOnce(string text,bool allowed,string expected,
                                     Func<bool> ready,Func<uint,Input[],int,uint> send)
    {
        if(!allowed || expected!=null || !SafeInline(text))return false;
        var keys=new Input[text.Length*2];
        for(int i=0;i<text.Length;i++){
            keys[2*i]=new Input(text[i],false);keys[2*i+1]=new Input(text[i],true);
        }
        // Send UTF-16 units exactly once. Never retry even after partial dispatch.
        return ready() && send((uint)keys.Length,keys,40)==keys.Length;
    }

    internal Delivery(Map frame)
    {
        window = new IntPtr(Convert.ToInt64(frame["hwnd"]));
        control = new IntPtr(Convert.ToInt64(frame["focus"]));
        GetWindowThreadProcessId(control,out process);
    }
    internal bool Matches()
    {
        Focus f = new Focus {size = Marshal.SizeOf(typeof(Focus))};
        uint pid;
        return window != IntPtr.Zero && control != IntPtr.Zero && process!=0 &&
            GetWindowThreadProcessId(control,out pid)!=0 && pid==process && GetGUIThreadInfo(0,ref f)
            && (f.flags & 30)==0 && window==f.active && window==GetForegroundWindow() && control==f.focus;
    }
    internal static string Inline(string text)
    {
        return String.Join(" ", text.Split(new[]{'\r','\n','\u2028','\u2029'}).Select(t=>t.Trim()).Where(t=>t.Length>0));
    }

    // Read only the bounded range immediately before the caret on explicit
    // restore. Do not simulate backspaces or Ctrl+Z in an unrelated editor.
    bool SelectOwnText(string expected)
    {
        try {
            if (!Matches() || String.IsNullOrEmpty(expected)) return false;
            AutomationElement item = AutomationElement.FocusedElement;
            object value;
            if (item == null || item.Current.IsPassword || !item.Current.HasKeyboardFocus ||
                !item.TryGetCurrentPattern(TextPattern.Pattern, out value)) return false;
            var ranges = ((TextPattern)value).GetSelection();
            if (ranges.Length!=1 || ranges[0].GetText(1).Length!=0) return false;
            var r = ranges[0].Clone();
            r.MoveEndpointByUnit(TextPatternRangeEndpoint.Start,TextUnit.Character,-expected.Length);
            if (r.GetText(expected.Length+1)!=expected || !Matches() ||
                !item.Equals(AutomationElement.FocusedElement)) return false;
            var current = ((TextPattern)value).GetSelection();
            if (current.Length!=1 || !current[0].Compare(ranges[0])) return false;
            r.Select();
            var selected=((TextPattern)value).GetSelection();
            return Matches() && item.Equals(AutomationElement.FocusedElement) &&
                selected.Length==1 && selected[0].Compare(r) && selected[0].GetText(expected.Length+1)==expected;
        } catch { return false; }
    }

    static uint stamp;
    static string previous;
    static bool hadText;
    internal static void RestoreClipboard()
    {
        if (stamp==0) return;
        try {
            if (GetClipboardSequenceNumber()==stamp) {
                if (hadText) SetPrivateText(previous);
                else Clipboard.Clear();
            }
        } catch { }
        stamp=0;
        previous=null;
    }
    static void SetPrivateText(string text)
    {
        var data=new DataObject();
        data.SetText(text);
        data.SetData("ExcludeClipboardContentFromMonitorProcessing",new System.IO.MemoryStream(new byte[4]));
        Clipboard.SetDataObject(data,true);
    }
    internal bool Paste(string text,string expected=null,bool allowTyping=false)
    {
        Typed=false;
        if (!Matches() || !SafeInline(text)) return false;
        try {
            if (ModifierDown()) return false;
            RestoreClipboard();
            uint baseline=GetClipboardSequenceNumber();
            var old=Clipboard.GetDataObject();
            // Do not destroy complex clipboard formats or read files/images.
            if (old!=null && !PlainClipboard(old.GetFormats(false))) {
                Typed=TryTypeOnce(text,allowTyping,expected,delegate {
                    return Matches() && SameLevel() && FieldUnchanged(true) &&
                        baseline==GetClipboardSequenceNumber() && !ModifierDown() && Matches();
                },SendInput);
                return Typed;
            }
            hadText=Clipboard.ContainsText();
            previous=hadText ? Clipboard.GetText() : null;
            if (!FieldUnchanged(false) || baseline!=GetClipboardSequenceNumber() || !Matches()) return false;
            SetPrivateText(text);
            stamp=GetClipboardSequenceNumber();
            if (!Matches() || Clipboard.GetText()!=text || stamp!=GetClipboardSequenceNumber()) {
                RestoreClipboard(); return false;
            }
            if (expected!=null && !SelectOwnText(expected)) {RestoreClipboard();return false;}
            if(ModifierDown() || !Matches() || stamp!=GetClipboardSequenceNumber()) {RestoreClipboard();return false;}
            var keys=new[]{new Input(17,false),new Input(86,false),new Input(86,true),new Input(17,true)};
            if (SendInput(4,keys,40)!=4) { RestoreClipboard();return false; }
            uint id=stamp;
            var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(600)};
            timer.Tick+=delegate { timer.Stop(); if(stamp==id) RestoreClipboard(); };
            timer.Start();
            return true;
        } catch { RestoreClipboard();return false; }
        finally { if (stamp==0) previous=null; }
    }
}
