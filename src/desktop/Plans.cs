using System;
using System.Linq;
using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Map = System.Collections.Generic.Dictionary<string,object>;

// The native worker owns capacity checks, inventory and download accounting.
// The same recommendation and explanation are shown before and after setup.
internal sealed partial class Panel
{
    bool alternativesOpen;
    static Map[] PlanRows(Map data,string field)
    {
        if(data==null)return new Map[0];
        object value;
        var plans=data.TryGetValue("plans",out value)?value as Map:null;
        var list=plans!=null && plans.TryGetValue(field,out value)?value as IEnumerable:null;
        return list==null ? new Map[0] : list.OfType<Map>().ToArray();
    }
    static Map Combination(Map state,string speech,string editor)
    {
        return PlanRows(state,"custom").FirstOrDefault(m=>Object.Equals(m["speech"],speech) && Object.Equals(m["editor"],editor));
    }
    static string VoiceName(string speech)
    {
        return speech=="sense"?"SenseVoice Small":"Qwen3-ASR "+speech.ToUpperInvariant();
    }
    static string EditorName(string editor)
    {
        if(editor=="raw")return P("仅原文","Transcript only","原文のみ");
        if(editor=="api")return P("个人 API","Your API","自分の API");
        return editor=="7b"?"Qwen2.5 7B":"Qwen3 "+editor.ToUpperInvariant();
    }
    static string PairName(string speech,string editor)
    {
        return VoiceName(speech)+(editor=="raw"?"   ·   ":"   +   ")+EditorName(editor);
    }
    static string PlanTitle(string id)
    {
        if(id=="eco")return P("省显存智能","Low-VRAM AI","省 VRAM・AI 編集");
        if(id=="light")return P("轻量听写","Light dictation","軽量入力");
        if(id=="enhanced")return P("增强识别","Larger speech model","大容量音声モデル");
        return P("标准智能","Standard AI","標準 AI");
    }
    static string PlanUse(string id)
    {
        if(id=="eco")return P("给游戏或其他 AI 留出更多显存。","Leave more VRAM for games or other AI apps.","ゲームや他の AI に VRAM を残せます。");
        if(id=="light")return P("仅转文字，无需独立显卡。","Transcription only. No dedicated GPU needed.","文字起こし専用。専用 GPU は不要です。");
        if(id=="enhanced")return P("试用更大的识别模型，下载量更大。","Try a larger speech model with a bigger download.","大きな音声モデルを試せます。取得容量が増えます。");
        return P("适合日常听写和中英混说。","For daily dictation and mixed Chinese and English.","普段の入力や中国語と英語の混在する発話に。");
    }
    static string PlanReason(string id)
    {
        switch(id){
            case "missing":return P("找不到自定义文字模型。请检查路径，也可以只做本地转写。",
                "Custom editor not found. Check the model path or use transcription only.",
                "カスタム文章モデルが見つかりません。パスを確認するか、文字起こしのみをお使いください。");
            case "busy":return P("当前可用显存较少。关闭占用显存的程序后，可在主界面重新检测。",
                "Free VRAM is low. Close other GPU apps and refresh on the main screen.",
                "空き VRAM が少なくなっています。他のアプリを閉じてメイン画面で再検出できます。");
            case "cpu":return P("没有检测到可用的 CUDA 环境。用 CPU 在本机转写，无需独立显卡。",
                "No CUDA device detected. Transcribe on the CPU without a dedicated GPU.",
                "CUDA 環境がないため、専用 GPU が不要な CPU での文字起こしをおすすめします。");
            case "memory":return P("本机内存或显存有限。只做本地转写，可以减少资源占用。",
                "Memory or VRAM is limited. Transcription alone uses less memory.",
                "メモリまたは VRAM が限られるため、文字起こしだけにして負荷を抑えます。");
            case "disk":return P("磁盘可用空间较少。优先使用已下载的模型，或腾出空间后重试。",
                "Disk space is low. Reuse installed models or free up space and retry.",
                "ディスクの空き容量が少ないため、既存モデルを使うか空き容量を増やしてください。");
            case "eco":return P("语音由 CPU 识别，把显存留给 4B 模型整理文字。",
                "Transcribe on the CPU to leave more VRAM for the 4B editor.",
                "CPU で音声を認識して、4B の文章編集に使う VRAM を確保します。");
            default:return P("这台电脑可运行两个模型。本地识别后，用 AI 去掉重复、整理改口。",
                "Your PC can run both models locally. AI removes repetition and keeps your corrections.",
                "端末内で音声を認識し、AI が重複や言い直しを整理できます。");
        }
    }
    static string PlanBlock(Map row)
    {
        switch((string)row["blocked"]){
            case "missing":return P("请检查模型路径","Check model path","モデルパスを確認");
            case "disk":return P("磁盘空间不足","Low disk space","ディスク容量不足");
            case "cuda":return P("需要 NVIDIA CUDA","Requires NVIDIA CUDA","NVIDIA CUDA が必要");
            case "memory":return P("内存或显存不足","Needs more RAM or VRAM","メモリまたは VRAM 不足");
            default:return P("暂不可用","Unavailable","利用不可");
        }
    }
    static string PlanAmount(int mb)
    {
        return mb>=1000?(mb/1000.0).ToString("0.00")+" GB":mb+" MB";
    }
    static string PlanCost(Map row)
    {
        if(Object.Equals(row["blocked"],"missing"))return P("缺少本地文件","Local file missing","ファイルなし");
        int mb=Convert.ToInt32(row["mb"]);
        return mb==0?P("无需下载","No download","ダウンロード不要"):
            P("还需下载约 ","Download ~","あと約 ")+PlanAmount(mb);
    }
    static string PlanAction(Map row,bool first)
    {
        if(!(bool)row["allowed"])return PlanBlock(row);
        bool download=Convert.ToInt32(row["mb"])>0;
        if((string)row["editor"]=="api")
            return download?P("下载并配置 API","Download and set up API","取得して API 設定"):P("配置 API","Set up API","API を設定");
        if(download)return first?P("下载并开始使用","Download and start","取得して開始"):P("下载并使用","Download and use","取得して使用");
        return first?P("开始使用","Get started","開始する"):P("使用此组合","Use this setup","この組み合わせを使う");
    }
    void UsePlan(Map row,bool first)
    {
        if(!(bool)row["allowed"] || setup || listening)return;
        string s=(string)row["speech"],e=(string)row["editor"];
        if(first)FinishPlan();
        else{
            if(size=="api" && !Ask(P("切换后会停用本次 API。改用本地组合吗？","Switch to this local setup and disconnect the current API?","現在の API を無効にして端末内の構成に切り替えますか？")+
                                     "\n\n"+PairName(s,e)+"\n"+PlanCost(row)))return;
            Get<PasswordBox>("Secret").Clear();
            Get<StackPanel>("Controls").IsEnabled=false;
        }
        Send(new {op="plan",speech=s,editor=e});
    }
    static void Primary(Button b)
    {
        b.Background=Brush("#07654F");b.Foreground=Brushes.White;b.FontWeight=FontWeights.SemiBold;
        b.Padding=new Thickness(17,10,17,10);
    }
    Border PlanCard(Map row,bool first,string reason)
    {
        bool main=reason!=null;
        string s=(string)row["speech"],e=(string)row["editor"];
        bool active=!first && speechSize==s && size==e && Convert.ToInt32(row["mb"])==0;
        var content=new DockPanel();
        var action=new StackPanel{Margin=new Thickness(14,0,0,0),VerticalAlignment=VerticalAlignment.Center};
        DockPanel.SetDock(action,Dock.Right);
        content.Children.Add(action);
        var copy=new StackPanel{VerticalAlignment=VerticalAlignment.Center};content.Children.Add(copy);
        var head=new WrapPanel();copy.Children.Add(head);
        if(main)head.Children.Add(new Border{Background=Brush("#C7EAD9"),CornerRadius=new CornerRadius(6),
            Padding=new Thickness(8,3,8,3),Margin=new Thickness(0,0,9,0),VerticalAlignment=VerticalAlignment.Center,
            Child=new TextBlock{Text=P("为你推荐","Recommended","おすすめ"),FontSize=13,Foreground=Brush("#065941"),FontWeight=FontWeights.SemiBold}});
        Line(head,PlanTitle((string)row["id"]),main?20:16).FontWeight=FontWeights.SemiBold;
        var pair=Line(copy,PairName(s,e),main?15:13);
        pair.Margin=new Thickness(0,1,0,1);
        if(main) {
            pair.FontWeight=FontWeights.SemiBold;
            Line(copy,PlanReason(reason),14).Margin=new Thickness(0,8,0,2);
        }
        else {
            var useCase=Line(copy,PlanUse((string)row["id"]),13);
            useCase.Margin=new Thickness(0,2,0,3);useCase.Foreground=Brush("#586964");
        }
        if(main && s=="sense")Line(copy,SenseHint(),13);
        if(!active){
            var status=Line(action,PlanCost(row),13);
            status.HorizontalAlignment=HorizontalAlignment.Center;
        }
        if(active) {
            var current=Line(action,P("✓  正在使用","✓  In use","✓  使用中"),15);
            current.FontWeight=FontWeights.SemiBold;current.Foreground=Brush("#09684C");
            current.HorizontalAlignment=HorizontalAlignment.Center;
        } else if((bool)row["allowed"]){
            var use=ActionButton(action,PlanAction(row,first),delegate{UsePlan(row,first);});
            use.Tag=row;
            if(main)Primary(use);
        } else {
            var blocked=Line(action,PlanBlock(row),13);
            blocked.Foreground=Brush("#994222");blocked.HorizontalAlignment=HorizontalAlignment.Center;
        }
        return new Border{Background=Brush(main?"#EAF7F2":"#F4F7F6"),CornerRadius=new CornerRadius(main?16:11),
            BorderBrush=Brush(main?"#B4DECD":"#E3EDE9"),BorderThickness=new Thickness(1),Tag=row,
            Margin=new Thickness(0,main?8:5,0,main?9:0),Padding=main?new Thickness(18,13,18,13):new Thickness(14,6,14,6),
            Child=content};
    }
    static string SenseHint()
    {
        return P("SenseVoice Small 适合普通话、英语、粤语、日语和韩语。",
                 "SenseVoice Small supports Mandarin, English, Cantonese, Japanese and Korean.",
                 "SenseVoice Small は中国語（普通話・広東語）、英語、日本語、韓国語に対応。");
    }
    static string LibraryTitle()
    {
        return P("模型库与个人 API","Model library and your API","モデルライブラリと自分の API");
    }
    static void RevealChoices(Expander panel)
    {
        // Only scroll on a user gesture. Worker updates rebuild the cards.
        panel.Expanded+=delegate(object sender,RoutedEventArgs args) {
            if(args.OriginalSource!=panel || !(panel.IsKeyboardFocusWithin || panel.IsMouseOver))return;
            panel.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
                new Action(delegate{if(panel.IsVisible && panel.IsExpanded)panel.BringIntoView();}));
        };
    }
    static Expander Extra(StackPanel stack,string title,StackPanel body)
    {
        var panel=new Expander{Header=title,Content=body,Margin=new Thickness(0,5,0,5),FontSize=15,
            Foreground=Brush("#07654F"),HorizontalContentAlignment=HorizontalAlignment.Stretch};
        RevealChoices(panel);
        stack.Children.Add(panel);
        return panel;
    }
    void OnboardCustom(StackPanel stack,Map data,Map chosen)
    {
        if(PlanRows(data,"custom").Length==0)return;
        var body=new StackPanel{Margin=new Thickness(0,10,0,0)};
        Extra(stack,LibraryTitle(),body);
        var pick=new WrapPanel();body.Children.Add(pick);
        Func<string,string[],int,ComboBox> menu=(title,labels,index)=>{
            var part=new StackPanel{Margin=new Thickness(0,0,14,0)};pick.Children.Add(part);
            Line(part,title,13);
            var select=new ComboBox{ItemsSource=labels,SelectedIndex=index,Width=192,Height=35,VerticalContentAlignment=VerticalAlignment.Center};
            System.Windows.Automation.AutomationProperties.SetName(select,title);
            part.Children.Add(select);
            return select;
        };
        string[] voices={"0.6b","sense","1.7b"},editors={"4b","7b","14b","raw","api"};
        var voice=menu(L.T("语音识别"),voices.Select(VoiceName).ToArray(),Array.IndexOf(voices,(string)chosen["speech"]));
        var edit=menu(L.T("文字整理"),editors.Select(EditorName).ToArray(),Array.IndexOf(editors,(string)chosen["editor"]));
        var action=new StackPanel();pick.Children.Add(action);
        var total=Line(action,"",13);
        Map choice=null;
        var apply=ActionButton(action,"",delegate{if(choice!=null)UsePlan(choice,true);});
        var hint=Line(body,"",13);
        Action changed=delegate{
            choice=voice.SelectedIndex<0 || edit.SelectedIndex<0?null:
                Combination(data,voices[voice.SelectedIndex],editors[edit.SelectedIndex]);
            apply.IsEnabled=choice!=null && (bool)choice["allowed"];
            apply.Content=choice==null?P("不可用","Unavailable","利用不可"):PlanAction(choice,true);
            total.Text=choice==null?"":PlanCost(choice);
            hint.Text=(choice!=null && Object.Equals(choice["speech"],"sense")?SenseHint()+" ":"")+
                (choice!=null && Object.Equals(choice["editor"],"api")?
                 P("先准备本地识别。下一步填写个人 API，确认后只向该服务发送待整理的文字。",
                   "Speech stays local. Enter your API details next. Only text is sent, after confirmation.",
                   "音声は端末で処理します。次に API を設定し、確認後に編集対象の文章だけを送ります。"):"");
            hint.Visibility=Visible(hint.Text.Length>0);
        };
        voice.SelectionChanged+=delegate{changed();};edit.SelectionChanged+=delegate{changed();};
        changed();
    }
    bool RenderPlans(StackPanel stack,Map data,bool first)
    {
        var rows=PlanRows(data,"items");
        if(rows.Length==0)return false;
        var plans=(Map)data["plans"];
        var rec=rows.FirstOrDefault(r=>Object.Equals(r["id"],plans["recommended"]));
        if(rec==null)return false;
        var hw=(Map)data["hardware"];
        if(first)Line(stack,P("欢迎使用随口写","Welcome to FewerKeys","こえうちへようこそ"),25).Margin=new Thickness(0,13,0,7);
        if(first && importedFile)Line(stack,ImportedMessage()).Foreground=Brush("#07654F");
        var hardware=new DockPanel{Margin=new Thickness(0,first?4:6,0,0)};stack.Children.Add(hardware);
        if(!first) {
            var refresh=ActionButton(hardware,L.T("重新检测"),delegate{Busy(L.T("正在检测硬件…"));Send(new{op="refresh"});});
            DockPanel.SetDock(refresh,Dock.Right);
            refresh.Padding=new Thickness(10,4,10,4);refresh.Margin=new Thickness(12,0,0,0);
        }
        string gpu=L.T((string)hw["gpu"]).Replace("NVIDIA GeForce ","").Replace(" Laptop GPU"," Laptop");
        var spec=Line(hardware,gpu+(hw["vram_gib"]==null?"":"   ·   "+Memory(hw["vram_gib"])+L.T(" 显存"))+
            "   ·   "+Memory(hw["ram_gib"])+L.T(" 内存"),13);
        spec.Foreground=Brush("#586964");
        if(!first)spec.ToolTip=Label("Hardware").ToolTip;
        stack.Children.Add(PlanCard(rec,first,(string)plans["reason"]));
        var other=new StackPanel();
        foreach(Map row in rows)if(row!=rec)other.Children.Add(PlanCard(row,first,null));
        var panel=Extra(stack,P("其他组合","Other setups","その他の組み合わせ"),other);
        if(!first) {
            panel.IsExpanded=alternativesOpen;
            panel.Expanded+=delegate{alternativesOpen=true;};
            panel.Collapsed+=delegate{alternativesOpen=false;};
        } else {
            OnboardCustom(stack,data,rec);
            var note=Line(stack,P("仅下载缺少的文件。来源包括 GitHub、Hugging Face 和 ModelScope（备用）。\n历史记录默认在本机加密保存 24 小时，最多 20 条，可在设置中关闭。",
                "Missing files come from GitHub, Hugging Face or the ModelScope mirror.\nHistory is encrypted locally for 24 hours (up to 20 entries). Turn it off in Settings.",
                "不足分のみ GitHub、Hugging Face または ModelScope（予備）から取得します。\n履歴は既定で最新 20 件を端末内で暗号化して 24 時間保存します。設定で無効化できます。"),13);
            note.Margin=new Thickness(0,18,0,8);note.Foreground=Brush("#586964");
            var row=new WrapPanel();stack.Children.Add(row);
            ActionButton(row,P("上一步","Back","戻る"),delegate{Welcome(data);});
            ImportButton(row);
            if(Object.Equals(data["cached"],true))ActionButton(row,
                P("沿用已安装模型","Keep installed models","既存モデルを使う"),
                delegate{FinishPlan();Send(new{op="plan",keep=true});});
        }
        return true;
    }
    void UpdatePlans(Map state)
    {
        var root=Get<StackPanel>("PlanOverview");
        var library=Get<Expander>("ModelLibrary");
        bool previous=root.Children.Count!=0;
        root.Children.Clear();
        bool plans=RenderPlans(root,state,false);
        root.Visibility=Visible(plans);
        library.Header=LibraryTitle();
        if(!plans || !previous)library.IsExpanded=!plans;
        Get<Grid>("LegacyHardware").Visibility=Visible(!plans);
        Label("Advice").Visibility=Visible(!plans);
        if(!plans)return;
        var recommended=PlanRows(state,"items").FirstOrDefault(r=>Object.Equals(r["id"],((Map)state["plans"])["recommended"]));
        bool active=recommended!=null && Object.Equals(recommended["speech"],speechSize) && Object.Equals(recommended["editor"],size);
        Label("CurrentPair").Text=P("正在使用   ","In use   ","使用中   ")+PairName(speechSize,size);
        Label("CurrentPair").Visibility=Visible(!active);
        foreach(var name in new[]{"Four","Seven","Fourteen","Raw"}) {
            var key=name=="Four"?"4b":name=="Seven"?"7b":name=="Fourteen"?"14b":"raw";
            var row=Combination(state,speechSize,key);
            if(row==null)continue;
            var b=Button(name);
            var detail=Label(name+"Detail");
            bool ok=(bool)row["allowed"];
            int mb=Convert.ToInt32(row["mb"]);
            bool installed=key=="raw" || Object.Equals(((Map)state["installed"])[key],true);
            b.Tag=!installed ? PlanAmount(mb):null;
            b.IsEnabled=ok;
            detail.Text=key==size?P("正在使用","In use","使用中"):!ok?PlanBlock(row):
                mb>0?P("下载 ","Download ","取得 ")+PlanAmount(mb):key=="raw"?L.T("保留原话"):installed?
                P("已安装","Installed","取得済み"):P("可从缓存安装","Use cache","キャッシュから導入");
            detail.Foreground=Brush(!ok?"#97451F":key==size?"#07654F":"#586964");
            b.ToolTip=ok?detail.Text:PlanBlock(row)+"   ·   "+PairName(speechSize,key);
        }
    }
}
