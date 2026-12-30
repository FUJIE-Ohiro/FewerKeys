using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using EndPoint = System.Windows.Automation.Text.TextPatternRangeEndpoint;

internal sealed partial class Delivery
{
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern bool QueryFullProcessImageNameW(IntPtr handle, uint flags, StringBuilder path, ref int length);

    // Process metadata only. Never touch the disk or wait for a provider here.
    internal static string EditorPath(Delivery target)
    {
        if(target==null || target.process!=target.windowProcess || !target.Matches())return null;
        IntPtr handle=OpenProcess(0x1000,false,target.process);
        if(handle==IntPtr.Zero)return null;
        try {
            int length=32768;
            var path=new StringBuilder(length);
            if(!QueryFullProcessImageNameW(handle,0,path,ref length))return null;
            string value=path.ToString();
            if(value.Length!=length || length<7 || value[1]!=':' || value[2]!='\\' ||
                !value.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) ||
                Path.GetFullPath(value)!=value || !target.Matches())return null;
            return value;
        } catch { return null; }
        finally {CloseHandle(handle);}
    }

    // Require the recording-time editor identity as well as the live HWND.
    // A native Edit has a dedicated handle. Shared HWNDs need a runtime ID.
    internal bool EditorMatches(AutomationElement item,int[] id)
    {
        if(initial==null || initial.Status!=TaskStatus.RanToCompletion ||
           !Matches() || !IsWindowEnabled(control) || item==null || item.Current.ProcessId!=process ||
           !item.Current.HasKeyboardFocus || !item.Current.IsEnabled ||
           !Object.Equals(item.GetCurrentPropertyValue(AutomationElement.IsPasswordProperty,true),false) ||
           (item.Current.ControlType!=ControlType.Edit && item.Current.ControlType!=ControlType.Document) ||
           id==null || id.Length<2 || !SameField(item.GetRuntimeId(),id))return false;
        var before=initial.Result;
        if(before!=null && before.Length==1 && before[0]==0){
            int style=GetWindowLongW(control,-16);
            if(item.Current.NativeWindowHandle!=control.ToInt32() || style==0 || (style & 0x820)!=0)return false;
        } else if(!SameField(before,id))return false;
        return Matches();
    }
}

// One successful insertion, explicitly started by the caller. No persistent
// state, global event handlers or text polling. Stop invalidates queued work.
internal sealed class CorrectionWatch
{
    const int Limit=256, Lifetime=20000, Quiet=2000, BindWindow=1500;
    readonly Dispatcher dispatcher;
    readonly DispatcherTimer timer;
    static int busy;
    Session active;
    Delivery editor;
    TextBox pad;
    int offset, length, appended;
    bool interiorOnly;
    string padCorrection;
    long due;
    bool composing;
    string source;
    Action<string> callback, status;
    bool announced;
    internal bool ReceivedSignal {get;private set;}

    sealed class Session
    {
        internal readonly Stopwatch Time=Stopwatch.StartNew();
        internal volatile bool Cancelled, Bound;
        internal string Outcome="unsupported";
        int changes;
        internal int Changes {get {return Volatile.Read(ref changes);}}
        internal bool Live {get {return !Cancelled && Time.ElapsedMilliseconds<Lifetime;}}
        internal void Changed(object sender,AutomationEventArgs args) {Interlocked.Increment(ref changes);}
        internal void Invalidated(object sender,AutomationPropertyChangedEventArgs args) {Cancelled=true;}
    }

    internal CorrectionWatch(Dispatcher dispatcher)
    {
        this.dispatcher=dispatcher;
        timer=new DispatcherTimer(DispatcherPriority.Background,dispatcher);
        timer.Interval=TimeSpan.FromMilliseconds(100);
        timer.Tick+=Tick;
    }

    internal void Stop() {Close("lost");}

    // Use when disabling or revoking. No late notices may repopulate deleted stats.
    internal void Discard() {status=null;Close("lost");}

    static void Report(Action<string> signal,string code)
    {
        if(signal!=null)signal(code);
    }

    void Announce(Session run)
    {
        if(run!=active || !run.Bound || announced)return;
        announced=true;
        Report(status,"bound");
    }

    void Close(string reason)
    {
        if(active==null)return;
        bool missing=active.Bound && !announced;
        var signal=status;
        ReceivedSignal=active.Changes!=0;
        active.Cancelled=true;
        active=null;
        status=null;
        timer.Stop();
        if(pad!=null){
            pad.TextChanged-=Edited;
            pad.LostKeyboardFocus-=Blur;
            TextCompositionManager.RemovePreviewTextInputStartHandler(pad,Composing);
            TextCompositionManager.RemovePreviewTextInputUpdateHandler(pad,Composing);
            TextCompositionManager.RemovePreviewTextInputHandler(pad,Committed);
            pad=null;
        }
        editor=null;
        callback=null;
        source=null;
        composing=false;
        appended=0;
        padCorrection=null;
        due=0;
        if(missing)Report(signal,"bound");
        Report(signal,reason);
    }

    static bool Eligible(string value)
    {
        return value!=null && value.Length>=2 && value.Length<=Limit && Delivery.SafeInline(value);
    }

    void Begin(string printed,Action<string> accepted,Action<string> signal)
    {
        ReceivedSignal=false;
        active=new Session();
        status=signal;
        announced=false;
        source=printed;
        callback=accepted;
        timer.Start();
    }

    void Finish(string value)
    {
        var accepted=callback;
        bool ok=active.Live && value!=source && Delivery.SafeInline(value) && value.Length<=Limit &&
            (value[0]==source[0] || value[value.Length-1]==source[source.Length-1]);
        Close(ok?"edited":"unstable");
        if(ok)accepted(value);
    }

    static bool Ready(TextBox box)
    {
        return box!=null && box.IsKeyboardFocused && !box.IsReadOnly && box.IsEnabled;
    }

    internal void Pad(TextBox box,int start,int size,string printed,Action<string> accepted,Action<string> signal=null)
    {
        Stop();
        if(!Ready(box)){Report(signal,"lost");return;}
        if(accepted==null || !Eligible(printed)){Report(signal,"unsupported");return;}
        if(size!=printed.Length ||
           start<0 || start>box.Text.Length-size || box.SelectionLength!=0 ||
           box.SelectionStart!=start+size || String.CompareOrdinal(box.Text,start,printed,0,size)!=0){
            Report(signal,"unmatched");return;
        }
        Begin(printed,accepted,signal);
        pad=box;offset=start;length=size;interiorOnly=true;
        pad.TextChanged+=Edited;
        pad.LostKeyboardFocus+=Blur;
        // Only composition state is used. Never inspect input event contents.
        TextCompositionManager.AddPreviewTextInputStartHandler(pad,Composing);
        TextCompositionManager.AddPreviewTextInputUpdateHandler(pad,Composing);
        TextCompositionManager.AddPreviewTextInputHandler(pad,Committed);
        active.Bound=true;
        Announce(active);
    }

    void Blur(object sender,KeyboardFocusChangedEventArgs args) {Stop();}
    void Composing(object sender,TextCompositionEventArgs args) {composing=true;}
    void Committed(object sender,TextCompositionEventArgs args)
    {
        if(composing && due!=0 && appended==0)due=active.Time.ElapsedMilliseconds+Quiet;
        composing=false;
    }

    // Edge additions are continuation. A deletion touching one edge
    // (including removal of the final full stop) has unambiguous offsets.
    static int Resize(int start,int size,int position,int removed,int added)
    {
        int at=position-start;
        if(at<0 || at>=size || removed>size-at || removed>=size ||
           (at==0 && removed==0) || added>Limit)return 0;
        int next=size-removed+added;
        return next<=Limit ? next : 0;
    }

    void Edited(object sender,TextChangedEventArgs args)
    {
        if(active==null || sender!=pad)return;
        active.Changed(null,null);
        if(!active.Live || !Ready(pad)){Stop();return;}
        if(args.Changes.Count!=1 ||
           args.UndoAction==UndoAction.Undo || args.UndoAction==UndoAction.Redo){
            Close("unstable");return;
        }
        var change=args.Changes.First();
        int end=offset+length;
        if(appended!=0){
            // Once typing has continued, inspect only change offsets. Never
            // read the continuation or merge it into the corrected sentence.
            int at=change.Offset-end;
            if(at<0 || at>appended || change.RemovedLength>appended-at){
                Close("unstable");return;
            }
            appended+=change.AddedLength-change.RemovedLength;
            if(appended<=0)Close("unstable");
            return;
        }
        if(change.Offset==end && change.RemovedLength==0 && change.AddedLength>0){
            // A correction committed before the append has its own bounded
            // snapshot. Only strictly interior edits can be separated safely.
            if(padCorrection==null || padCorrection==source){Close("continued");return;}
            appended=change.AddedLength;
            return;
        }
        interiorOnly=interiorOnly && change.Offset>offset && change.Offset+change.RemovedLength<end;
        length=Resize(offset,length,change.Offset,change.RemovedLength,change.AddedLength);
        if(length==0){Close("unstable");return;}
        padCorrection=interiorOnly && !composing && offset<=pad.Text.Length-length ?
            pad.Text.Substring(offset,length) : null;
        due=active.Time.ElapsedMilliseconds+Quiet;
    }

    void Tick(object sender,EventArgs args)
    {
        if(active==null)return;
        if(active.Cancelled || (editor!=null ? !editor.Matches() : !Ready(pad))){Stop();return;}
        if(!active.Bound && active.Time.ElapsedMilliseconds>=BindWindow){Close("unsupported");return;}
        if(!active.Live){Close(Expiry(active));return;}
        if(pad==null || (composing && appended==0) || due==0 || active.Time.ElapsedMilliseconds<due)return;
        if(appended!=0){
            if(pad.SelectionLength!=0 || pad.SelectionStart<offset+length ||
               pad.SelectionStart>offset+length+appended){Close("unstable");return;}
            Finish(padCorrection);
            return;
        }
        if(offset>pad.Text.Length-length || pad.SelectionLength!=0 ||
            pad.SelectionStart<offset || pad.SelectionStart>offset+length){Close("unstable");return;}
        Finish(pad.Text.Substring(offset,length));
    }

    string Expiry(Session run)
    {
        return !run.Bound ? "unsupported" : run.Changes==0 && due==0 && !composing ? "quiet" : "unstable";
    }

    // A name here can only veto, never grant. Callers must supply a path
    // explicitly authorized by the user. No program is enrolled on discovery.
    static readonly System.Text.RegularExpressions.Regex SensitiveProgram =
        new System.Text.RegularExpressions.Regex(
            @"^(?:cmd|conhost|openconsole|windowsterminal|wt|powershell|powershell_ise|pwsh|wsl|wslhost|"+
            @"ubuntu|bash|zsh|sh|git-bash|mintty|hyper|terminal|tabby|alacritty|wezterm(?:-gui)?|kitty|"+
            @"putty|mobaxterm|conemu(?:64)?|securecrt|xshell|ttermpro|warp|rio|cmder|contour|windterm|"+
            @"wscript|cscript|mshta|rundll32|regedit|regedt32|taskmgr|control|explorer|lockapp|logonui|"+
            @"lsass|winlogon|consent|credentialuibroker|securityhealthsystray|sechealthui|windowssecurity|"+
            @"applicationframehost|osk|textinputhost|fewerkeys(?:\.desktop)?|mstsc|msrdc|rdclient|wfreerdp|"+
            @"vmconnect|vmware(?:-vmx)?|virtualbox(?:vm)?|qemu-.+|x2goclient|tvnviewer|vncviewer|rustdesk|"+
            @"anydesk|teamviewer|parsec|sunloginclient|todesk|quickassist|remotedesktop|remotehelp|scrcpy|"+
            @"1password|keepass(?:xc)?|bitwarden|nordpass|enpass|dashlane|keeper|roboform|lastpass|"+
            @"authenticator|protonpass|yubioath|veracrypt|tailscale|openvpn|wireguard)(?:[0-9._ -].*)?$|"+
            @"(?:password|keychain|passvault|remote[ _-]?desktop|credential|secure[ _-]?shell|authenticator|pinentry)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // Only when the user opens the editor picker. No window titles or documents.
    internal static string[] RunningEditors()
    {
        var paths=new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Process[] candidates;
        try { candidates=Process.GetProcesses(); }
        catch {return new string[0];}
        foreach(var process in candidates)using(process) {
            try {
                if(process.MainWindowHandle==IntPtr.Zero)continue;
                string path=process.MainModule.FileName;
                if(!Blocked(path) && new DriveInfo(path).DriveType==DriveType.Fixed && File.Exists(path))
                    paths.Add(path);
            } catch {continue;}
        }
        return paths.OrderBy(p=>Path.GetFileName(p),StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static bool Blocked(string path)
    {
        try {
            if(String.IsNullOrWhiteSpace(path) || path.Length<8 || path.Length>1024 ||
                !((path[0]>='A' && path[0]<='Z') || (path[0]>='a' && path[0]<='z')) ||
                path[1]!=':' || path[2]!='\\' || path.IndexOf(':',2)>=0 ||
                !path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) ||
                path.Any(Char.IsControl) || Path.GetFullPath(path)!=path)return true;
            string name=Path.GetFileNameWithoutExtension(path);
            return String.IsNullOrWhiteSpace(name) || name.Trim()!=name ||
                name.EndsWith(".",StringComparison.Ordinal) ||
                path.Substring(3).Split('\\').Any(part=>part.Length==0 ||
                    part.IndexOfAny(Path.GetInvalidFileNameChars())>=0 ||
                    SensitiveProgram.IsMatch(Path.GetFileNameWithoutExtension(part)));
        } catch {return true;}
    }

    internal void External(Delivery target,string allowedPath,string printed,Action<string> accepted,Action<string> signal=null)
    {
        Stop();
        if(Blocked(allowedPath)){Report(signal,"unsafe");return;}
        if(target==null || accepted==null || !Eligible(printed) ||
           printed.Length<4 || printed.Any(Char.IsSurrogate) ||
           System.Globalization.StringInfo.ParseCombiningCharacters(printed).Length!=printed.Length){
            Report(signal,"unsupported");return;
        }
        if(!target.Matches()){Report(signal,"lost");return;}
        if(Interlocked.CompareExchange(ref busy,1,0)!=0){Report(signal,"busy");return;}
        Begin(printed,accepted,signal);
        editor=target;
        var run=active;
        // One background MTA worker for the entire observation, including
        // registration and cleanup. A stalled provider cannot queue more.
        Task.Run(delegate {
            string result=null;
            int version=-1;
            try {result=Observe(run,target,allowedPath,printed,out version);}
            catch {result=null;run.Outcome=run.Bound?"unstable":"unsupported";}
            finally {Interlocked.Exchange(ref busy,0);}
            if(!dispatcher.HasShutdownStarted)
                dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate {
                    if(run!=active)return;
                    if(run.Cancelled || !target.Matches()){Stop();return;}
                    if(!run.Live){Close(Expiry(run));return;}
                    if(result==null){Close(run.Outcome);return;}
                    if(version!=run.Changes){Close("unstable");return;}
                    Finish(result);
                }));
        });
    }

    static bool Writable(AutomationElement item,TextPatternRange span)
    {
        object pattern;
        object attribute=span.GetAttributeValue(TextPattern.IsReadOnlyAttribute);
        if(attribute==TextPattern.MixedAttributeValue)return false;
        bool? readOnly=attribute as bool?;
        if(readOnly==true)return false;
        if(item.TryGetCurrentPattern(ValuePattern.Pattern,out pattern))
            return !((ValuePattern)pattern).Current.IsReadOnly;
        return readOnly==false;
    }

    static TextPatternRange Caret(TextPattern text)
    {
        var ranges=text.GetSelection();
        return ranges.Length==1 && ranges[0].CompareEndpoints(EndPoint.Start,ranges[0],EndPoint.End)==0 ?
            ranges[0] : null;
    }

    // Both anchors are inside the insertion. If a provider drops, collapses
    // or expands a boundary, never reconstruct it from nearby document text.
    static TextPatternRange Interior(TextPatternRange sentence)
    {
        if(sentence.CompareEndpoints(EndPoint.Start,sentence,EndPoint.End)>=0)return null;
        var inside=sentence.Clone();
        if(inside.MoveEndpointByUnit(EndPoint.Start,TextUnit.Character,1)!=1 ||
           inside.MoveEndpointByUnit(EndPoint.End,TextUnit.Character,-1)!=-1 ||
           inside.CompareEndpoints(EndPoint.Start,inside,EndPoint.End)>=0)return null;
        return inside;
    }

    static bool SamePath(Delivery target,string path)
    {
        return String.Equals(Delivery.EditorPath(target),path,StringComparison.OrdinalIgnoreCase);
    }

    // A correction of the last glyph can put the cursor at the very end.
    // Never enlarge the range to find it. For a deleted full stop, require
    // that the entire live range shrank to the previous inner endpoint.
    static bool TailOnly(string printed,string value)
    {
        if(value.Length==printed.Length)
            return String.CompareOrdinal(printed,0,value,0,value.Length-1)==0;
        return value.Length==printed.Length-1 &&
            (printed.EndsWith("。",StringComparison.Ordinal) || printed.EndsWith(".",StringComparison.Ordinal)) &&
            printed.StartsWith(value,StringComparison.Ordinal);
    }

    // Some UIA providers move both live end points past a same-width edit.
    // Measure distances with clones only (no reads of the surrounding text).
    // Keep the original trailing distance or shrink back to it. Never extend
    // past either live range. Reject long suffixes and ambiguous drift.
    const int SuffixLimit=1024;
    static int Following(TextPatternRange span)
    {
        return span.Clone().MoveEndpointByUnit(EndPoint.End,TextUnit.Character,SuffixLimit);
    }
    static int WidthChange(TextPatternRange span,int width)
    {
        var measured=span.Clone();
        measured.MoveEndpointByUnit(EndPoint.End,TextUnit.Character,-width);
        return measured.CompareEndpoints(EndPoint.End,span,EndPoint.Start);
    }

    // The external provider reports no insert/delete offsets. A caret
    // beyond the old end with the same distance to the suffix is a possible
    // continuation. Classify only with stable internal anchors. Never learn
    // an earlier edit from this event or read a live range grown at its end.
    static bool Continued(TextPatternRange span,TextPatternRange inside,TextPatternRange caret,
                          int suffix,int width,out bool uncertain)
    {
        uncertain=false;
        if(caret==null)return false;
        int edge=caret.CompareEndpoints(EndPoint.End,span,EndPoint.End);
        if(edge<0)return false;
        int growth=WidthChange(span,width);
        if(edge==0 && growth<=0)return false;
        uncertain=true;
        if(Following(caret)!=suffix)return false;
        int outer=Following(span);
        if(outer<suffix || outer>=SuffixLimit-1 || growth<0)return false;
        if(edge>0){
            var inner=Interior(span);
            return growth==0 && outer>suffix && inner!=null &&
                inside.Compare(inner) && Following(inside)==outer+1;
        }
        // Some controls grow the sentence range while the inner end stays
        // put. If both move there is no proof and we skip without reading.
        var right=inside.Clone();
        return outer==suffix && growth>0 && Following(inside)>suffix+1 &&
            right.MoveEndpointByUnit(EndPoint.End,TextUnit.Character,-(width-1))==-(width-1) &&
            right.CompareEndpoints(EndPoint.End,span,EndPoint.Start)==0;
    }

    static bool GuardRange(TextPatternRange span,TextPatternRange inside,TextPatternRange caret,
                           int suffix,int width,out TextPatternRange safe,out bool tail)
    {
        tail=false;
        safe=span.Clone();
        if(caret==null)return false;
        int trim=suffix-Following(safe);
        if(trim<0 || trim>32)return false;
        if(trim==0 && SameInterior(safe,inside,caret,out tail))return true;
        var inner=inside.Clone();
        int extra=suffix+1-Following(inner);
        if(extra<1 || extra<trim || extra>trim+1 ||
           (trim!=0 && safe.MoveEndpointByUnit(EndPoint.End,TextUnit.Character,-trim)!=-trim) ||
           inner.MoveEndpointByUnit(EndPoint.End,TextUnit.Character,-extra)!=-extra ||
           Following(safe)!=suffix || Following(inner)!=suffix+1)return false;
        var length=safe.Clone();
        // Repair only same-width edits with the caret strictly inside the sentence.
        return length.MoveEndpointByUnit(EndPoint.End,TextUnit.Character,-width)==-width &&
               length.CompareEndpoints(EndPoint.Start,safe,EndPoint.Start)==0 &&
               length.CompareEndpoints(EndPoint.End,safe,EndPoint.Start)==0 &&
               SameInterior(safe,inner,caret,out tail) && !tail;
    }

    static bool SameInterior(TextPatternRange sentence,TextPatternRange original,TextPatternRange cursor,
                             out bool tail)
    {
        tail=false;
        if(cursor==null || cursor.CompareEndpoints(EndPoint.Start,original,EndPoint.Start)<0)return false;
        var current=Interior(sentence);
        if(current==null)return false;
        tail=cursor.CompareEndpoints(EndPoint.End,sentence,EndPoint.End)==0;
        if(!tail)return original.Compare(current) && cursor.CompareEndpoints(EndPoint.End,original,EndPoint.End)<=0;
        if(original.Compare(current))return true;
        if(cursor.CompareEndpoints(EndPoint.End,original,EndPoint.End)!=0)return false;
        return current.MoveEndpointByUnit(EndPoint.End,TextUnit.Character,1)==1 && current.Compare(original);
    }

    string Observe(Session run,Delivery target,string path,string printed,out int version)
    {
        version=-1;
        // SendInput returns before the application consumes the insertion.
        // Make exactly one bounded attempt to bind the resulting caret.
        Thread.Sleep(180);
        if(!run.Live || Thread.CurrentThread.GetApartmentState()!=ApartmentState.MTA)return null;
        if(!SamePath(target,path)){run.Outcome="lost";return null;}
        var item=AutomationElement.FocusedElement;
        if(item==null)return null;
        var id=item.GetRuntimeId();
        object pattern;
        if(!target.EditorMatches(item,id)){run.Outcome="unsafe";return null;}
        if(!item.TryGetCurrentPattern(TextPattern.Pattern,out pattern))return null;
        var text=(TextPattern)pattern;
        if(!run.Live || !target.Matches())return null;
        Automation.AddAutomationPropertyChangedEventHandler(item,TreeScope.Element,run.Invalidated,
            AutomationElement.HasKeyboardFocusProperty,AutomationElement.IsPasswordProperty,
            AutomationElement.IsEnabledProperty);
        try {
            if(!run.Live || !target.Matches())return null;
            Automation.AddAutomationEventHandler(TextPattern.TextChangedEvent,item,TreeScope.Element,run.Changed);
            try {
                if(!run.Live || !target.Matches())return null;
                var caret=Caret(text);
                if(caret==null)return null;
                var sentence=caret.Clone();
                run.Outcome="unmatched";
                if(sentence.MoveEndpointByUnit(EndPoint.Start,TextUnit.Character,-printed.Length)!=-printed.Length)return null;
                if(!Writable(item,sentence)){run.Outcome="unsafe";return null;}
                var inside=Interior(sentence);
                int suffix=Following(sentence);
                if(inside==null || suffix<0 || suffix>=SuffixLimit-1 || Following(inside)!=suffix+1 || !run.Live || !target.Matches() ||
                   !target.EditorMatches(AutomationElement.FocusedElement,id) ||
                   !run.Live || run.Time.ElapsedMilliseconds>=BindWindow || run.Changes!=0 ||
                   sentence.GetText(printed.Length+1)!=printed || !run.Live ||
                   run.Time.ElapsedMilliseconds>=BindWindow || run.Changes!=0)return null;
                var after=Caret(text);
                if(after==null || !caret.Compare(after) || run.Changes!=0)return null;
                run.Outcome="unstable";
                run.Bound=true;
                if(!dispatcher.HasShutdownStarted)
                    dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate {Announce(run);}));
                version=0;
                long next=0;
                string previous=null;
                while(run.Live){
                    Thread.Sleep(150);
                    if(!run.Live || !target.Matches() || !item.Current.HasKeyboardFocus){run.Outcome="lost";return null;}
                    if(version!=run.Changes){
                        version=run.Changes;
                        previous=null;
                        next=run.Time.ElapsedMilliseconds+Quiet;
                    }
                    if(next==0 || run.Time.ElapsedMilliseconds<next)continue;
                    var cursor=Caret(text);
                    bool tail,uncertain;
                    if(Continued(sentence,inside,cursor,suffix,printed.Length,out uncertain)){
                        if(run.Live && version==run.Changes && SamePath(target,path) &&
                           target.EditorMatches(AutomationElement.FocusedElement,id) && Writable(item,sentence))
                            run.Outcome="continued";
                        return null;
                    }
                    if(uncertain)return null;
                    TextPatternRange safe;
                    if(!GuardRange(sentence,inside,cursor,suffix,printed.Length,out safe,out tail) ||
                       !SamePath(target,path) || !run.Live)return null;
                    if(!Writable(item,safe) || !target.EditorMatches(AutomationElement.FocusedElement,id)){
                        run.Outcome="unsafe";return null;
                    }
                    if(!run.Live)return null;
                    if(version!=run.Changes)continue;
                    // An opaque provider may grow both anchors after a tail
                    // insertion, then put the caret back inside. Never read
                    // past the original width, even in that case.
                    if(WidthChange(safe,printed.Length)>0 || !run.Live)return null;
                    if(version!=run.Changes)continue;
                    string value=safe.GetText(printed.Length);
                    if(version!=run.Changes)continue;
                    if(!Eligible(value) || value.Length>printed.Length || value==printed || value[0]!=printed[0] ||
                       (tail ? !TailOnly(printed,value) : value[value.Length-1]!=printed[printed.Length-1]))return null;
                    if(previous!=null)return previous==value && run.Live && target.Matches() &&
                        target.EditorMatches(AutomationElement.FocusedElement,id) && Writable(item,safe) &&
                        run.Live && version==run.Changes ? value : null;
                    // A second, identical result guards against transient
                    // composition text, undo and edits still being applied.
                    previous=value;
                    next=run.Time.ElapsedMilliseconds+750;
                }
                return null;
            } finally {
                Automation.RemoveAutomationEventHandler(TextPattern.TextChangedEvent,item,run.Changed);
            }
        } finally {
            Automation.RemoveAutomationPropertyChangedEventHandler(item,run.Invalidated);
        }
    }

    internal static void SelfTest()
    {
        if(Resize(4,5,8,1,0)!=4 || Resize(4,5,5,2,1)!=4 || Resize(4,5,6,0,1)!=6 ||
           Resize(4,5,3,2,1)!=0 || Resize(4,5,8,2,1)!=0 || Resize(4,5,4,5,1)!=0 ||
           Resize(4,5,4,0,1)!=0 || Resize(4,5,9,0,1)!=0 || Resize(4,5,6,0,Limit)!=0 ||
           Eligible("a\nb") || Eligible(new string('x',Limit+1)) ||
           Blocked(@"C:\Windows\notepad.exe") || !Blocked("notepad.exe") ||
           Blocked(@"C:\Apps\chrome.exe") || Blocked(@"C:\Apps\unknown.exe") ||
           !Blocked(@"C:\Apps\Bitwarden.exe") || !Blocked(@"C:\Apps\WindowsTerminal.exe") ||
           !Blocked(@"C:\Apps\mstsc.exe") || !Blocked(@"C:\Apps\logonui.exe") ||
           !Blocked(@"C:\Apps\..\notepad.exe") || !Blocked(@"\\server\share\notepad.exe"))
            throw new InvalidOperationException("Correction range or application boundary");
    }
}
