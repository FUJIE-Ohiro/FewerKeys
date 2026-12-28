using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Text;
using Map = System.Collections.Generic.Dictionary<string,object>;

internal sealed partial class Panel
{
    // Exercised by package-check without touching a real profile, hotkeys, or clipboard.
    void PreviewExtras(string directory, Map fixture)
    {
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
            if(!journal.PasteAll)throw new InvalidOperationException("Paste default");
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
            indicator.Layout("idle");
            var root=(Grid)window.Content;
            var dims=new Size(window.Width,window.Height);
            Action<string> save=delegate(string name) {
                root.Measure(dims);root.Arrange(new Rect(dims));root.UpdateLayout();
                File.WriteAllBytes(System.IO.Path.Combine(directory,name+".png"),Png(root,(int)dims.Width,(int)dims.Height));
            };
            var state=new Map(fixture);
            state["cached"]=false;
            state["downloads"]=new Map{{"4b","约 3.28 GB"}};
            state["speech"]=new Map{{"size","0.6b"},{"installed",new Map{{"0.6b",false},{"1.7b",false}}},
                {"downloads",new Map{{"0.6b",811},{"1.7b",2084}}}};
            var data=new Map(state);
            data["hardware"]=new Map{{"gpu","NVIDIA GeForce RTX 3080 Laptop GPU"},{"ram_gib",32},{"vram_gib",16},{"cuda",true}};
            data["advice"]=new Map{{"suitable","4b"}};
            ClearResult();
            Get<TextBox>("Pad").Clear();
            Welcome(data);save("welcome");
            foreach(string id in new[]{"zh","en","ja"}) {
                ChangeLanguage(id);save("plan-"+id);
                FinishPlan();Progress("正在下载 语音识别模型 0.6B（0.85 GB）",42,false);save("progress-"+id);
                Update(fixture);
                if(id=="en" && Label("EditKey").Text!="Right Alt") throw new InvalidOperationException("Language");
                VoiceStatus("",false);
                Tab(false);save("main-"+id);
                Tab(true);save("api-"+id);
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
