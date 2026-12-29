using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Text;
using Map = System.Collections.Generic.Dictionary<string,object>;

internal sealed partial class Panel
{
    // Deterministic preview input. No installation paths or hardware probes.
    static Map PreviewModels(Map source,bool ready,int vram)
    {
        var data=new Map(source);
        bool eco=vram==6,light=vram==0;
        string speech=eco || light?"sense":"0.6b";
        data["cached"]=ready;
        data["size"]=data["defaultLocal"]=light?"raw":"4b";
        data["hardware"]=new Map((Map)source["hardware"]);
        var hw=(Map)data["hardware"];
        hw["gpu"]=light?"CPU":eco?"NVIDIA GeForce RTX 3060 Laptop GPU":"NVIDIA GeForce RTX 3080 Laptop GPU";
        hw["ram_gib"]=eco?16:32;hw["cuda"]=!light;
        hw["vram_gib"]=light?null:(object)vram;
        hw["free_vram_gib"]=light?null:(object)(vram-1);
        data["installed"]=new Map{{"4b",ready && !light},{"7b",false},{"14b",false}};
        data["downloads"]=new Map{{"4b","约 3.28 GB"},{"7b","约 5.46 GB"},{"14b","约 9.78 GB"}};
        data["speech"]=new Map{{"size",speech},
            {"installed",new Map{{"0.6b",ready && speech=="0.6b"},{"1.7b",false},{"sense",ready && speech=="sense"}}},
            {"downloads",new Map{{"0.6b",829},{"1.7b",2084},{"sense",164}}}};
        var options=new System.Collections.Generic.List<Map>();
        var presets=new System.Collections.Generic.List<Map>();
        foreach(string s in new[]{"0.6b","sense","1.7b"})
        foreach(string e in new[]{"4b","7b","14b","raw","api"}) {
            int voice=ready && speech==s?0:s=="sense"?172:s=="0.6b"?869:2204;
            int edit=e=="7b"?5465:e=="14b"?9783:e!="4b" || (ready && !light)?0:3278;
            string blocked=e=="raw" || e=="api"?"":light?"cuda":eco && (s!="sense" || e!="4b")?"memory":"";
            var item=new Map{{"speech",s},{"editor",e},{"mb",voice+edit},{"allowed",blocked==""},{"blocked",blocked}};
            options.Add(item);
            if(e=="4b" || (s=="sense" && e=="raw"))
                presets.Add(new Map(item){{"id",e=="raw"?"light":s=="0.6b"?"standard":s=="sense"?"eco":"enhanced"}});
        }
        data["plans"]=new Map{{"custom",options},{"items",presets},
            {"recommended",light?"light":eco?"eco":"standard"},{"reason",light?"cpu":eco?"eco":"standard"}};
        return data;
    }
    static void CheckDelivery()
    {
        if(!Delivery.PlainClipboard(new[]{"UnicodeText","Text","Locale"}))
            throw new InvalidOperationException("Plain clipboard");
        foreach(string format in new[]{"HTML Format","Rich Text Format","FileDrop","Bitmap","unknown"})
            if(Delivery.PlainClipboard(new[]{"UnicodeText",format}))throw new InvalidOperationException("Rich clipboard");
        if(!Delivery.SameField(new[]{42,8},new[]{42,8}) || Delivery.SameField(new[]{42,8},new[]{42,9}) ||
           Delivery.SameField(null,null) || Delivery.SameField(new int[0],new int[0]))
            throw new InvalidOperationException("Field guard");
        int waits=0;
        if(!Delivery.Released(()=>true,()=>waits==0,()=>waits++) || waits!=1 ||
           Delivery.Released(()=>waits==1,()=>true,()=>waits++) || waits!=2 ||
           Delivery.Released(()=>true,()=>true,()=>waits++) || waits!=6)
            throw new InvalidOperationException("Bounded release and target check");
        int sends=0;
        const string value="你好🎤";
        Func<uint,Delivery.Input[],int,uint> test=delegate(uint n,Delivery.Input[] keys,int size) {
            sends++;
            if(n!=value.Length*2 || size!=40)throw new InvalidOperationException("Keyboard shape");
            for(int i=0;i<n;i++)
                if(keys[i].type!=1 || keys[i].code!=0 || keys[i].scan!=value[i/2] || keys[i].flags!=(4+2*(i%2)))
                    throw new InvalidOperationException("Unicode event");
            return sends==1 ? n : 1u;
        };
        foreach(string bad in new[]{null,"","abc\n","x\t","test\r","\u2028","\u2029",new string('a',4097)})
            if(Delivery.TryTypeOnce(bad,true,null,()=>true,test))throw new InvalidOperationException("Unsafe characters");
        if(Delivery.TryTypeOnce(value,false,null,()=>true,test) ||
           Delivery.TryTypeOnce(value,true,"previous",()=>true,test) ||
           Delivery.TryTypeOnce(value,true,null,()=>false,test) || sends!=0 ||
           !Delivery.TryTypeOnce(value,true,null,()=>true,test) ||
           Delivery.TryTypeOnce(value,true,null,()=>true,test) || sends!=2)
            throw new InvalidOperationException("Fallback must be guarded and single-use");
    }

    // Exercised by package-check without touching a real profile, hotkeys, or clipboard.
    void PreviewExtras(string directory, Map fixture)
    {
        CheckDelivery();
        if(!FreshDelivery(1999,0) || FreshDelivery(2000,0) || !FreshDelivery(Int32.MinValue,Int32.MaxValue))
            throw new InvalidOperationException("Reject stale UI deliveries, including tick rollover");
        if(Delivery.Inline(" A\tB\r\nC\u001b\u001dD\u2028E ")!="A B C D E")
            throw new InvalidOperationException("Control characters became commands");
        foreach(string reason in new[]{"start","stop","focus","held","partial","typed","secret-text"})
            RecordInput(InputCode(reason));
        if(inputCodes.Count!=5 || inputCodes[0]!="X01" || inputCodes[1]!="S11" || inputCodes[2]!="S02" ||
           DeliveryIssue(Delivery.Problem.Changed)!="C02" || DeliveryIssue(Delivery.Problem.Dispatch)!="S01")
            throw new InvalidOperationException("Diagnostic codes");
        inputCodes.Clear();
        string rootDir=System.IO.Path.Combine(directory,"profile-"+Guid.NewGuid().ToString("N"));
        string file=System.IO.Path.Combine(rootDir,"recent.dpapi");
        journal=new Journal(rootDir);
        try {
            var now=DateTime.UtcNow;
            for(int i=0;i<21;i++) journal.Add(new Entry{At=now.Ticks,Raw="test-raw-"+i,Text="Hello!"});
            if(journal.Failed || journal.Items.Count!=20 || !File.Exists(file) ||
               Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains("test-raw"))
                throw new InvalidOperationException("Encrypted history failed");
            journal=new Journal(rootDir);
            if(journal.Items.Count!=20 || journal.Items[0].Raw!="test-raw-20" ||
               journal.Prune(now.AddHours(23)) || !journal.Prune(now.AddHours(24)) || journal.Items.Count!=0)
                throw new InvalidOperationException("History expiry failed");
            journal.Hours=-1;
            journal.Add(new Entry{At=now.Ticks,Raw="only in memory",Text="session"});
            if(File.Exists(file) || journal.Items.Count!=1)throw new InvalidOperationException("Session");
            journal.Hours=0;journal.Save();
            journal.Add(new Entry{At=now.Ticks,Raw="ignore",Text="ignore"});
            if(File.Exists(file) || journal.Items.Count!=0)throw new InvalidOperationException("Off");
            journal.Hours=24;
            journal.Add(new Entry{At=now.Ticks,Raw="Please buy milk, sorry, just watermelon.",Text="Please buy just watermelon.",Pending=true});
            if(!journal.PasteAll || journal.PasteOnly)throw new InvalidOperationException("Paste default");
            if(journal.HideLoadTip || journal.HideEdgeTip)throw new InvalidOperationException("Hint defaults");
            DismissHint(false,true);
            var prefs=new Journal(rootDir);
            if(!prefs.HideLoadTip || prefs.HideEdgeTip)throw new InvalidOperationException("Loading hint persistence");
            SaveTipChoice(false,false);
            DismissHint(true,true);
            prefs=new Journal(rootDir);
            if(prefs.HideLoadTip || !prefs.HideEdgeTip)throw new InvalidOperationException("Edge hint persistence");
            SaveTipChoice(true,false);
            loadDismissed=false;
            UpdateHints("loadingSpeech",null);
            if(hintTimer==null || !hintTimer.IsEnabled)throw new InvalidOperationException("Missing load timer");
            UpdateHints("recognizing",null);
            if(hintTimer!=null)throw new InvalidOperationException("Stale load timer");
            journal.PasteOnly=true;journal.Preferences();
            if(!new Journal(rootDir).PasteOnly)throw new InvalidOperationException("Strict paste preference");
            journal.PasteOnly=false;
            journal.PasteAll=false;journal.Preferences();
            if(new Journal(rootDir).PasteAll)throw new InvalidOperationException("Paste preference");
            var fixtureItem=new Entry{Text="private result",Raw="private speech"};
            foreach(bool pending in new[]{false,true}) {
                fixtureItem.Pending=pending;
                var card=Toolbar(fixtureItem,false);
                var toolbar=(StackPanel)card.Child;
                int count=0;
                foreach(UIElement part in toolbar.Children) {
                    var b=part as Button;
                    if(b==null)continue;
                    if(!(b.Content is System.Windows.Shapes.Path) || b.Focusable ||
                        String.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(b)) ||
                        (b.Name=="Undo" && b.IsEnabled==pending))throw new InvalidOperationException("Toolbar");
                    count++;
                }
                card.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
                card.Arrange(new Rect(card.DesiredSize));card.UpdateLayout();
                if(count!=6 || card.ActualHeight>54 || card.ActualWidth>300)throw new InvalidOperationException("Toolbar layout");
                File.WriteAllBytes(System.IO.Path.Combine(directory,pending?"pending.png":"toolbar.png"),
                    Png(card,(int)card.ActualWidth,(int)card.ActualHeight));
            }
            journal.PasteAll=true;journal.Preferences();
            var meter=indicator.Layout("recording");
            var peakBar=(System.Windows.Shapes.Rectangle)((Canvas)meter.Child).Children[10];
            if(peakBar.Height!=3)throw new InvalidOperationException("Meter silence");
            foreach(var n in new[]{24,56,29,45,75,61,15,35,85,43,90})indicator.Level(n);
            meter.UpdateLayout();
            if(peakBar.Height<20)throw new InvalidOperationException("Meter response");
            File.WriteAllBytes(System.IO.Path.Combine(directory,"speaking.png"),
                Png(meter,(int)meter.ActualWidth,(int)meter.ActualHeight));
            for(int i=0;i<24;i++)indicator.Level(0);
            if(peakBar.Height>3.1)throw new InvalidOperationException("Meter decay");
            indicator.Countdown(5);meter.UpdateLayout();
            if(((TextBlock)((Canvas)meter.Child).Children[21]).Text!="00:05")throw new InvalidOperationException("Countdown");
            File.WriteAllBytes(System.IO.Path.Combine(directory,"countdown.png"),Png(meter,(int)meter.ActualWidth,(int)meter.ActualHeight));
            foreach(string phase in new[]{"recognizing","editing","loadingSpeech","loadingText","idle"}) {
                ActivityWave(phase);
                var shape=(System.Windows.Shapes.Path)indicator.Layout(phase).Child;
                if(SystemParameters.ClientAreaAnimation && (phase!="idle")!=shape.RenderTransform.HasAnimatedProperties)
                    throw new InvalidOperationException("Processing motion");
            }
            var root=(Grid)window.Content;
            var dims=new Size(window.Width,window.Height);
            Action<string> save=delegate(string name) {
                root.Measure(dims);root.Arrange(new Rect(dims));root.UpdateLayout();
                File.WriteAllBytes(System.IO.Path.Combine(directory,name+".png"),Png(root,(int)dims.Width,(int)dims.Height));
            };
            var data=PreviewModels(fixture,false,16);
            var main=PreviewModels(fixture,true,16);
            var constrained=PreviewModels(fixture,true,6);
            ClearResult();
            Get<TextBox>("Pad").Clear();
            Welcome(data);save("welcome");
            foreach(string id in new[]{"zh","en","ja"}) {
                ChangeLanguage(id);
                string expected=id=="zh"?"FewerKeys · 随口写":id=="ja"?"FewerKeys · こえうち":"FewerKeys";
                if(window.Title!=expected || Get<TextBlock>("BrandName").Text!=expected)
                    throw new InvalidOperationException("Localized app name mismatch: "+id);
                foreach(string kind in new[]{"loadingSpeech","loadingText","start","end","both"}) {
                    var sample=HintCard(kind,!VoiceIndicator.IsLoading(kind));
                    sample.Measure(new Size(Double.PositiveInfinity,Double.PositiveInfinity));
                    sample.Arrange(new Rect(sample.DesiredSize));sample.UpdateLayout();
                    if(sample.ActualHeight>200 || sample.ActualWidth>321)
                        throw new InvalidOperationException("Hint overflow "+id);
                    File.WriteAllBytes(System.IO.Path.Combine(directory,"hint-"+kind+"-"+id+".png"),
                        Png(sample,(int)Math.Ceiling(sample.ActualWidth),(int)Math.Ceiling(sample.ActualHeight)));
                }
                save("plan-"+id);
                var groups=Get<StackPanel>("WorkspaceBody").Children.OfType<Expander>().ToArray();
                if(groups.Length!=2 || groups.Any(g=>g.IsExpanded))throw new InvalidOperationException("Plan defaults");
                groups[0].IsExpanded=true;save("options-"+id);groups[0].IsExpanded=false;
                groups[1].IsExpanded=true;
                var parts=(WrapPanel)((StackPanel)groups[1].Content).Children[0];
                var voices=(ComboBox)((StackPanel)parts.Children[0]).Children[1];
                var editors=(ComboBox)((StackPanel)parts.Children[1]).Children[1];
                var apply=(Button)((StackPanel)parts.Children[2]).Children[1];
                if(voices.Items.Count!=3 || editors.Items.Count!=5)throw new InvalidOperationException("Plan menu");
                voices.SelectedIndex=1;editors.SelectedIndex=4;
                if(!apply.IsEnabled || !apply.Content.ToString().Contains("API"))throw new InvalidOperationException("API setup");
                save("custom-"+id);
                if(id=="zh"){
                    Plans(PreviewModels(fixture,false,6));save("eco-zh");
                    Plans(PreviewModels(fixture,false,0));save("light-zh");
                }
                FinishPlan();Progress("正在下载 语音识别模型 0.6B（0.85 GB）",42,false);save("progress-"+id);
                var job=new Map {
                    {"op","transfer"},{"initial",true},{"phase","downloading"},{"canUse",true},
                    {"label","Qwen3-4B-Instruct-2507"},{"done",1432000000},{"total",2497281120L},
                    {"speed",2516000},{"eta",424},{"hasMirror",true},{"mode","auto"},{"source","primary"}
                };
                Receive(job);save("transfer-"+id);
                var firstCard=transfer.Card;
                job["phase"]="error";job["code"]="TIMEOUT";
                Receive(job);save("transfer-error-"+id);
                if(!setup || !transfer.Initial || transfer.Card!=firstCard || Get<StackPanel>("SetupTransfers").Children.Count!=1)
                    throw new InvalidOperationException("Setup transfer");
                job["initial"]=false;job["phase"]="paused";job["code"]="";
                Receive(job);
                if(!setup)throw new InvalidOperationException("Wait for the main state before leaving setup");
                Update(main);save("transfer-paused-"+id);
                if(setup || transfer==null || transfer.Initial || Get<StackPanel>("Controls").IsEnabled ||
                   !Get<TextBox>("Pad").IsEnabled || Get<StackPanel>("MainTransfers").Children.Count!=1)
                    throw new InvalidOperationException("Background transfer disabled dictation");
                job["phase"]="cancelled";Receive(job);
                if(transfer!=null || !Get<StackPanel>("Controls").IsEnabled)
                    throw new InvalidOperationException("Release the model controls");
                if(!L.T("正在解包 SenseVoice CPU").Contains("SenseVoice") ||
                   !L.T("SenseVoice 加载失败，请检查模型和可用内存。").Contains("SenseVoice"))
                    throw new InvalidOperationException("SenseVoice status");
                Update(main);
                if(id=="en" && Label("EditKey").Text!="Right Alt") throw new InvalidOperationException("Language");
                VoiceStatus("",false);
                var scroll=Get<ScrollViewer>("MainBody");
                Get<Expander>("ModelPane").IsExpanded=true;
                Get<Expander>("ModelLibrary").IsExpanded=false;
                Tab(false);scroll.ScrollToTop();save("main-"+id);
                if(!Object.Equals(Button("SpeechSense").Tag,"172 MB") || Button("Speech06").Tag!=null ||
                   !Button("Four").IsEnabled || Get<StackPanel>("PlanOverview").Children.Count!=3)
                    throw new InvalidOperationException("Model availability");
                SettingsPage();save("settings-"+id);ClosePage();
                Get<Expander>("ModelLibrary").IsExpanded=true;
                root.UpdateLayout();scroll.ScrollToBottom();save("library-"+id);
                Tab(true);root.UpdateLayout();scroll.ScrollToBottom();save("api-"+id);
                Update(constrained);Tab(false);
                if(!Button("SpeechSense").IsEnabled || !Button("Four").IsEnabled || Button("Seven").IsEnabled ||
                   Button("Speech06").IsEnabled || Button("Speech17").IsEnabled || !Label("Status").Text.Contains("SenseVoice"))
                    throw new InvalidOperationException("Low VRAM combinations");
                if(id=="zh"){root.UpdateLayout();scroll.ScrollToBottom();save("constrained-zh");}
                History();save("history-"+id);ClosePage();
                Welcome(data);
            }
            if(new Journal(rootDir).Language!="ja")throw new InvalidOperationException("Preferences");
        } finally {
            foreach(string name in new[]{"interface.json","recent.dpapi"})File.Delete(System.IO.Path.Combine(rootDir,name));
            if(Directory.Exists(rootDir))Directory.Delete(rootDir);
        }
    }
}
