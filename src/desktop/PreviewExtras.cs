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

    // A fake transport replaces Send; the preview never asks for microphone access.
    void CheckStudioLayout(Grid root,string id,Action<string> save)
    {
        Action<string> click=name=>Button(name).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        foreach(var key in new[]{"Models","Journal","Preferences","Personal","Home"}){
            click(key);
            if(section!=key || Get<Border>("SideRail").Visibility!=Visibility.Visible ||
                Get<ScrollViewer>("MainBody").Visibility!=Visible(key=="Home" || key=="Models") ||
                Get<StackPanel>("DictationPage").Visibility!=Visible(key=="Home") ||
                Get<StackPanel>("ModelPage").Visibility!=Visible(key=="Models") ||
                Get<ScrollViewer>("Workspace").Visibility!=Visible(key!="Models" && key!="Home"))
                throw new InvalidOperationException("Wrong section "+key);
        }
        // Keep the active learning state reachable on the home screen.
        bool saved=learning.Enabled;
        learning.Enabled=true;PersonalNotice();
        if(Button("LearningSelect").Content.ToString().IndexOf("＋",StringComparison.Ordinal)<0)
            throw new InvalidOperationException("Missing app picker");
        save("home-enabled-"+id);
        if(id=="zh"){
            var synthetic=new[]{@"C:\Fixture\SampleA.exe",@"C:\Fixture\SampleB.exe",@"C:\Fixture\SampleC.exe"};
            learning.Apps.AddRange(synthetic);RefreshLearningStatus();
            save("home-apps-zh");
            foreach(string sample in synthetic)learning.Apps.Remove(sample);
        }
        learning.Enabled=saved;PersonalNotice();
        padTicket="fixture";
        if(StudioReply(new Map{{"phase","done"},{"padTicket","stale"}}) || padTicket!="fixture")
            throw new InvalidOperationException("Stale pad response");
        ActivityWave("recording");StudioLevel(74);
        if(!Button("PadRecord").IsEnabled || Get<Border>("StopIcon").Visibility!=Visibility.Visible)
            throw new InvalidOperationException("Stop control missing");
        if(id=="zh")save("home-recording-zh");
        ActivityWave("recognizing");
        if(Button("PadRecord").IsEnabled)throw new InvalidOperationException("Busy record button");
        if(!StudioReply(new Map{{"phase","error"},{"padTicket","fixture"}}) || padTicket!=null)
            throw new InvalidOperationException("Stuck capture");
        ActivityWave("idle");
        var compact=new Size(695,440);
        root.Measure(compact);root.Arrange(new Rect(compact));root.UpdateLayout();
        var scroller=Get<ScrollViewer>("MainBody");
        if(scroller.ScrollableHeight<=0 || scroller.ScrollableWidth>0 || Button("PadRecord").ActualWidth<70)
            throw new InvalidOperationException("Compact dictation layout");
        foreach(string key in sections){
            var tile=Button(key);var row=(StackPanel)tile.Content;
            if(row.DesiredSize.Width>tile.ActualWidth-2-tile.Padding.Left-tile.Padding.Right)
                throw new InvalidOperationException("Sidebar label overflow "+id+" "+key);
        }
        save("home-reset-"+id);
    }

    void CheckNoise()
    {
        bool setting=journal.Denoise;
        var sent=new System.Collections.Generic.List<Map>();
        var view=new NoiseCheck(new StackPanel(),command=>sent.Add(json.Deserialize<Map>(json.Serialize(command))));
        noiseCheck=view;
        string label=view.Toggle.Content.ToString();
        Action click=delegate{view.Toggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));};
        Func<string> start=delegate{
            click();
            Map request=sent.Last();
            Guid id;
            if((string)request["op"]!="noiseCheck" || !Guid.TryParse((string)request["ticket"],out id) ||
                view.Toggle.Content.ToString()==label)throw new InvalidOperationException("Noise request");
            return (string)request["ticket"];
        };
        string first=start(),opening=view.Status.Text;
        view.Tick(2500);
        Receive(new Map{{"op","noiseStarted"},{"ticket","expired"}});
        if(view.Status.Text!=opening)throw new InvalidOperationException("Premature countdown");
        click();
        if(sent.Count!=2 || (string)sent.Last()["op"]!="noiseCancel" || (string)sent.Last()["ticket"]!=first)
            throw new InvalidOperationException("Noise cancellation");
        string second=start();
        Receive(new Map{{"op","noiseResult"},{"ticket",first},{"kind","busy"}});
        if(second==first || view.Status.Text!=opening)throw new InvalidOperationException("Stale noise result");
        Receive(new Map{{"op","noiseStarted"},{"ticket",second}});
        if(!view.Status.Text.Contains("3"))throw new InvalidOperationException("Noise countdown");
        view.Tick(1000);
        Receive(new Map{{"op","noiseStarted"},{"ticket",second}});
        if(!view.Status.Text.Contains("2"))throw new InvalidOperationException("Duplicate noise start");
        view.Tick(3000);
        view.Tick(10000);
        if((string)sent.Last()["op"]!="noiseCancel" || (string)sent.Last()["ticket"]!=second ||
            view.Toggle.Content.ToString()!=label)throw new InvalidOperationException("Noise timeout");
        var messages=new System.Collections.Generic.HashSet<string>();
        foreach(string kind in new[]{"quiet","moderate","loud","hum","silent","clipping","unstable","error","busy","cancelled"}){
            string id=start();
            if(kind!="busy")Receive(new Map{{"op","noiseStarted"},{"ticket",id}});
            Receive(new Map{{"op","noiseResult"},{"ticket",id},{"kind",kind},{"level",-42},{"humHz",kind=="hum"?60:0}});
            string note=view.Status.Text;
            if(!messages.Add(note) || String.IsNullOrEmpty(note) || journal.Denoise!=setting ||
                view.Toggle.Content.ToString()!=label || kind=="hum" && (!note.Contains("60 Hz") || !note.Contains("-42 dBFS")))
                throw new InvalidOperationException("Noise advice "+kind);
        }
        string hidden=start();
        CancelNoiseCheck();
        if((string)sent.Last()["op"]!="noiseCancel" || (string)sent.Last()["ticket"]!=hidden)
            throw new InvalidOperationException("Hidden noise check");
        string left=start();
        ClosePage();
        if(noiseCheck!=null || (string)sent.Last()["op"]!="noiseCancel" || (string)sent.Last()["ticket"]!=left)
            throw new InvalidOperationException("Leaving noise check");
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
        var learningDir=System.IO.Path.Combine(rootDir,"personal-v1");
        learning=new Learning(learningDir);
        ReadPrompt(rootDir);
        if(String.IsNullOrWhiteSpace(factoryPrompt) || !ValidTemplate(factoryPrompt) || ValidTemplate("broken\tend") ||
           !StorePrompt("test local prompt") || Encoding.UTF8.GetString(File.ReadAllBytes(promptPath)).Contains("test local prompt"))
            throw new InvalidOperationException("Prompt validation or persistence");
        personalPrompt="";
        ReadPrompt(rootDir);
        if(personalPrompt!="test local prompt" || !StorePrompt(null) || File.Exists(promptPath))throw new InvalidOperationException("Prompt revert");
        journal.Denoise=true; journal.Preferences();
        if(!new Journal(rootDir).Denoise)throw new InvalidOperationException("Audio preference");
        journal.Denoise=false; journal.Preferences();
        try {
            CorrectionWatch.SelfTest();
            LearningTests.Run(rootDir);
            CheckPersonal();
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
                   !Get<TextBox>("Pad").IsEnabled || !Button("PadRecord").IsEnabled ||
                   Get<StackPanel>("MainTransfers").Children.Count!=1)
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
                Get<Expander>("ModelLibrary").IsExpanded=false;
                Tab(false);MarkSection("Home");scroll.ScrollToTop();save("main-"+id);
                CheckStudioLayout(root,id,save);
                ShowModels();save("models-"+id);
                if(!Object.Equals(Button("SpeechSense").Tag,"172 MB") || Button("Speech06").Tag!=null ||
                   !Button("Four").IsEnabled || Get<StackPanel>("PlanOverview").Children.Count!=3)
                    throw new InvalidOperationException("Model availability");
                SettingsPage();save("settings-"+id);
                noiseCheck.Status.Text="-42 dBFS  ·  "+NoiseCheck.Advice("hum",60);
                noiseCheck.Status.Visibility=Visibility.Visible;
                save("noise-"+id);CheckNoise();
                LearningPage();save("learning-"+id);ClosePage();
                PromptPage();save("prompt-"+id);ClosePage();
                LearningReport();save("report-"+id);ClosePage();
                LearningCheckPage();save("learncheck-"+id);ClosePage();
                LearningFeedbackPage();save("feedback-preview-"+id);ClosePage();
                ShowModels();Get<Expander>("ModelLibrary").IsExpanded=true;
                root.UpdateLayout();scroll.ScrollToBottom();save("library-"+id);
                Tab(true);root.UpdateLayout();scroll.ScrollToBottom();save("api-"+id);
                Update(constrained);Tab(false);
                if(!Button("SpeechSense").IsEnabled || !Button("Four").IsEnabled || Button("Seven").IsEnabled ||
                   Button("Speech06").IsEnabled || Button("Speech17").IsEnabled || !Label("Status").Text.Contains("SenseVoice"))
                    throw new InvalidOperationException("Low VRAM combinations");
                if(id=="zh"){root.UpdateLayout();scroll.ScrollToBottom();save("constrained-zh");}
                History();save("history-"+id);
                if(section!="Journal")throw new InvalidOperationException("History navigation");
                if(id=="zh"){
                    var record=Get<StackPanel>("WorkspaceBody").Children.OfType<Border>().Last();
                    var historyItem=(StackPanel)record.Child;
                    var actions=(DockPanel)historyItem.Children[0];
                    var more=(Button)actions.Children[0];
                    if(historyItem.Children[2].Visibility!=Visibility.Collapsed)throw new InvalidOperationException("History detail default");
                    more.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    if(historyItem.Children[2].Visibility!=Visibility.Visible)throw new InvalidOperationException("History disclosure");
                    save("history-detail-zh");
                }
                ClosePage();
                Welcome(data);
            }
            if(new Journal(rootDir).Language!="ja")throw new InvalidOperationException("Preferences");
        } finally {
            StopLearningWatch();
            learning.Clear();
            if(Directory.Exists(learningDir))Directory.Delete(learningDir);
            foreach(string name in new[]{"interface.json","recent.dpapi"})File.Delete(System.IO.Path.Combine(rootDir,name));
            if(Directory.Exists(rootDir))Directory.Delete(rootDir);
        }
    }
}
