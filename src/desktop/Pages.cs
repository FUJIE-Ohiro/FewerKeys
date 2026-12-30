using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using Map = System.Collections.Generic.Dictionary<string,object>;
using Forms = System.Windows.Forms;

internal sealed partial class Panel
{
    static TextBlock Line(System.Windows.Controls.Panel itemHolder,string content,double font=14)
    {
        var line=new TextBlock{Text=content,FontSize=font,TextWrapping=TextWrapping.Wrap,
            Foreground=Brush("#284842"),Margin=new Thickness(0,4,0,5)};
        if(font>=19) line.FontWeight=FontWeights.SemiBold;
        itemHolder.Children.Add(line);
        return line;
    }
    static Button ActionButton(System.Windows.Controls.Panel holder,string title,Action act)
    {
        var btn=new Button{Content=title,Background=Brush("#E5F4EE"),Foreground=Brush("#07654F"),
            Margin=new Thickness(0,4,6,4),Padding=new Thickness(10,7,10,7)};
        if(act!=null)btn.Click+=delegate{act();};
        holder.Children.Add(btn);return btn;
    }
    bool Ask(string question)
    {
        bool yes=false;
        var stack=new StackPanel {Margin=new Thickness(24)};
        var dialog=new Window{Owner=window.IsVisible?window:null,Title=BrandName,Width=438,
            SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,
            WindowStartupLocation=window.IsVisible?WindowStartupLocation.CenterOwner:WindowStartupLocation.CenterScreen,
            Content=stack,ShowInTaskbar=false,Topmost=true};
        Line(stack,question,15);
        var row=new WrapPanel {HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};
        stack.Children.Add(row);
        ActionButton(row,P("取消","Cancel","キャンセル"),dialog.Close).IsCancel=true;
        ActionButton(row,P("确认","Confirm","確認"),delegate{yes=true;dialog.Close();});
        dialog.ShowDialog();return yes;
    }
    StackPanel Page()
    {
        RemoveNoiseCheck();
        if(welcoming)ShowShell(false);
        else if(historyOpen)MarkSection("Journal");
        else if(settingsOpen && section!="Personal")MarkSection("Preferences");
        var scroll=Get<ScrollViewer>("Workspace"); scroll.Visibility=Visibility.Visible;
        scroll.ScrollToTop();
        var body=Get<StackPanel>("WorkspaceBody");
        body.Children.Clear();return body;
    }
    void ClosePage()
    {
        RemoveNoiseCheck();
        ForgetPromptPreview();
        settingsOpen=false;historyOpen=false;welcoming=false;
        MarkSection("Home");
        Get<ScrollViewer>("Workspace").Visibility=Visibility.Collapsed;
        Get<StackPanel>("WorkspaceBody").Children.Clear();

        PersonalNotice();
    }
    Action<Map> shortcutFeedback;
    void PickShortcut(string title,Action<string,string> picked,Action<string> error)
    {
        if(listening){error("busy");return;}
        var stack=new StackPanel{Margin=new Thickness(24)};
        var dialog=new Window{Owner=window,Title=title,Width=434,Content=stack,ShowInTaskbar=false,
            SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,
            WindowStartupLocation=WindowStartupLocation.CenterOwner};
        string token=Guid.NewGuid().ToString("N");
        var heading=Line(stack,P("正在准备…","Getting ready…","準備中…"),19);
        Line(stack,P("按下想用的键或组合键，再全部松开。比如右 Ctrl、F8 或 Ctrl+Shift+J。",
            "Press your shortcut and release all keys. Try Right Ctrl, F8 or Ctrl+Shift+J.",
            "キーを押し、すべて離してください。例：右 Ctrl、F8、Ctrl+Shift+J。"));
        Line(stack,P("Esc 取消。切换窗口或等待 15 秒也会取消。","Esc, switching windows or waiting 15 seconds cancels.",
            "Esc、ウィンドウの切り替え、または 15 秒の経過でキャンセルします。"),13);
        ActionButton(stack,P("取消","Cancel","キャンセル"),dialog.Close).HorizontalAlignment=HorizontalAlignment.Right;
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(15)};
        timer.Tick+=delegate{dialog.Close();};
        shortcutFeedback=delegate(Map answer){
            if((string)answer["ticket"]!=token)return;
            var code=answer["code"] as string;
            var label=answer["label"] as string;
            if(label=="ready"){heading.Text=P("请按快捷键","Press a shortcut","キーを押してください");return;}
            if(code!=null)picked(code,L.T(label));
            else if(label!="cancel")error(label);
            dialog.Close();
        };
        dialog.ContentRendered+=delegate {
            timer.Start();
            Send(new {op="shortcutPick",ticket=token,hwnd=new WindowInteropHelper(dialog).Handle.ToInt64()});
        };
        dialog.PreviewKeyDown+=delegate(object sender,System.Windows.Input.KeyEventArgs e){
            e.Handled=true;
            if(e.Key==System.Windows.Input.Key.Escape)dialog.Close();
        };
        bool closing=false;
        dialog.Closing+=delegate{closing=true;};
        dialog.Deactivated+=delegate{if(!closing && dialog.IsVisible)dialog.Close();};
        try{dialog.ShowDialog();}
        finally{
            timer.Stop();
            shortcutFeedback=null;
            Send(new {op="shortcutCancel"});
        }
    }
    void ShortcutSettings(StackPanel stack)
    {
        var actions=PreferenceRow(stack,P("听写快捷键","Dictation shortcuts","音声入力キー"));
        // Older clients without editable bindings still show their actual keys.
        if(!lastState.ContainsKey("editBinding")) {
            Line(stack,Label("EditKey").Text+"  "+Label("EditLabel").Text+"      "+Label("RawKey").Text+
                P("  原文输入      Esc  取消录音","  Original      Esc  Cancel","  原文入力      Esc  キャンセル"));
            return;
        }
        var row=new WrapPanel{Margin=new Thickness(0,4,0,0)};stack.Children.Add(row);
        var msg=Line(stack,"",13);
        Action<string> error=delegate(string reason){
            msg.Foreground=Brush("#A14424");
            msg.Visibility=Visibility.Visible;
            if(reason=="typing")msg.Text=P("为避免影响打字，请加上 Ctrl、Alt 或 Win。",
                "Include Ctrl, Alt or Win to avoid interrupting typing.","文字入力との重複を避けるため、Ctrl、Alt または Win を追加してください。");
            else if(reason=="altgr")msg.Text=P("请用左 Alt 录入 Ctrl+Alt 组合，避免与 AltGr 打字冲突。",
                "Use Left Alt with Ctrl to avoid an AltGr typing conflict.","AltGr 入力と重なるため、Ctrl と左 Alt をお使いください。");
            else if(reason=="reserved")msg.Text=P("这个键用于系统操作或常用编辑功能，请换一组。",
                "This shortcut is reserved for the system or editing. Try another.","システムや編集操作用のキーです。他のキーをお試しください。");
            else if(reason=="busy")msg.Text=P("请先结束录音或完成服务设置。","Finish recording or service setup first.","録音またはサービス設定を完了してください。");
            else msg.Text=P("暂不支持这个键，请尝试其他快捷键。","Unsupported key. Try another shortcut.","このキーは使用できません。他のキーをお試しください。");
        };
        Action changed=null;
        Func<string,string,string,Button> picker=(title,binding,key)=>{
            var group=new StackPanel{Orientation=Orientation.Horizontal};
            row.Children.Add(group);
            var labelText=Line(group,title,13);
            labelText.VerticalAlignment=VerticalAlignment.Center;
            labelText.Foreground=Brush("#172C29");
            Button cap=null;
            cap=ActionButton(group,L.T((string)lastState[key]),delegate{
                PickShortcut(title,delegate(string code,string label){
                    cap.Tag=code;cap.Content=label;changed();
                },error);
            });
            cap.Tag=lastState[binding];cap.MinWidth=90;
            cap.Margin=new Thickness(10,3,24,3);
            cap.Padding=new Thickness(10,5,10,5);
            cap.Foreground=Brush("#172C29");cap.Background=Brush("#FFFFFF");
            cap.BorderBrush=Brush("#D7E2DF");cap.BorderThickness=new Thickness(1,1,1,2);
            cap.ToolTip=P("点击并按新快捷键","Click and press a new shortcut","クリックして新しいキーを押す");
            System.Windows.Automation.AutomationProperties.SetName(cap,title);
            return cap;
        };
        var edit=picker(P("智能整理","AI edit","AI 整理"),"editBinding","editKey");
        var raw=picker(P("原文输入","Original","原文入力"),"rawBinding","rawKey");
        Action<string,string> submit=(first,second)=>{
            row.IsEnabled=actions.IsEnabled=false;
            Send(new {op="shortcuts",edit=first,raw=second});
        };
        var reset=PreferenceButton(actions,P("恢复默认","Reset","既定に戻す"),delegate{submit("alt_right","ctrl_right");});
        reset.Background=Brush("#FFFFFF");
        var apply=PreferenceButton(actions,P("应用","Apply","適用"),
            delegate{submit((string)edit.Tag,(string)raw.Tag);});
        changed=delegate{
            bool duplicate=Object.Equals(edit.Tag,raw.Tag);
            bool modified=!Object.Equals(edit.Tag,lastState["editBinding"]) || !Object.Equals(raw.Tag,lastState["rawBinding"]);
            apply.Visibility=Visible(modified);
            apply.IsEnabled=!duplicate && modified;
            reset.Visibility=Visible(modified || !Object.Equals(edit.Tag,"alt_right") || !Object.Equals(raw.Tag,"ctrl_right"));
            msg.Foreground=Brush("#A14424");
            msg.Text=duplicate?P("请为两种操作选择不同的键。","Choose two different keys.","別々のキーを選択してください。"):"";
            msg.Visibility=Visible(duplicate);
        };
        changed();
        if(lastState.ContainsKey("shortcutResult")) {
            string result=(string)lastState["shortcutResult"];
            lastState.Remove("shortcutResult");
            msg.Visibility=Visibility.Visible;
            if(result=="saved"){
                msg.Foreground=Brush("#087C66");
                msg.Text=P("快捷键已保存并生效。","Shortcuts saved and active.","キーを保存し、適用しました。");
            } else if(result=="busy")msg.Text=P("请先结束录音或完成服务设置。","Finish recording or service setup first.","録音またはサービス設定を完了してください。");
            else if(result=="temporary")msg.Text=P("保存失败，新快捷键仅本次有效。","Could not save. New shortcuts apply to this session only.","保存失敗。今回は新しいキーを使用します。");
            else msg.Text=P("快捷键已被占用或不可用，仍使用原设置。","A key is in use or unavailable. Previous shortcuts retained.","キーが使用中か無効です。元の設定を維持します。");
        }
        PreferenceNote(stack,P("点击键帽更改快捷键。录音时再按一次结束，Esc 取消。",
            "Click a key to change it. Press again to stop recording, or Esc to cancel.",
            "クリックでキーを変更。録音中は同じキーで終了、Esc でキャンセル。"));
    }
    void SettingsPage()
    {
        if(welcoming || setup || journal==null || lastState==null)return;
        ClosePage();settingsOpen=true;
        var stack=Page();
        var header=PreferenceRow(stack,P("设置","Settings","設定"),true);
        PreferenceButton(header,P("我的提示词","My prompt","マイプロンプト"),PromptPage);
        var source=Get<ComboBox>("Locale");
        var language=PreferenceList(stack,P("界面语言","Language","表示言語"),source.ItemsSource,source.SelectedIndex);
        language.SelectionChanged+=delegate { if(language.SelectedIndex>=0)source.SelectedIndex=language.SelectedIndex; };
        ShortcutSettings(stack);
        InputPreference(stack);
        NoisePreference(stack);
        RetentionPreference(stack);
        PreferenceRow(stack,P("听写提醒","Dictation reminders","音声入力の通知"));
        var tips=new WrapPanel{Margin=new Thickness(0,6,0,0)};
        stack.Children.Add(tips);
        var loadTip=new CheckBox{Content=P("模型加载较慢时提醒","Slow model loading","モデルの読み込みが遅いとき"),
            IsChecked=!journal.HideLoadTip,Margin=new Thickness(0,4,24,4),Foreground=Brush("#172C29"),FontSize=13};
        var edgeTip=new CheckBox{Content=P("可能没录全开头或结尾时提醒","Possible cut-off speech","冒頭や末尾が欠けた可能性があるとき"),
            IsChecked=!journal.HideEdgeTip,Margin=new Thickness(0,4,0,4),Foreground=Brush("#172C29"),FontSize=13};
        loadTip.Click+=delegate { SaveTipChoice(false,loadTip.IsChecked!=true); };
        edgeTip.Click+=delegate { SaveTipChoice(true,edgeTip.IsChecked!=true); };
        loadToggle=loadTip;edgeToggle=edgeTip;
        tips.Children.Add(loadTip);tips.Children.Add(edgeTip);
    }
    void History()
    {
        if(welcoming || setup || journal==null || lastState==null)return;
        ClosePage();historyOpen=true;
        var stack=Page();
        var heading=new DockPanel();stack.Children.Add(heading);
        if(journal.Items.Count!=0){
            var clear=ActionButton(heading,P("清空历史","Clear history","全件削除"),delegate{
                if(!Ask(P("删除全部本地听写记录？试写框文字保留。","Delete all history? The pad stays intact.","全履歴を削除しますか？入力欄は残ります。")))return;
                ticket=null;editing=null;ForgetCurrent();journal.Items.Clear();journal.Save();History();
            });
            DockPanel.SetDock(clear,Dock.Right);clear.Background=Brushes.Transparent;clear.Foreground=Brush("#815549");
        }
        Line(heading,P("历史记录","History","履歴"),23).Foreground=Brush("#172C29");
        int hours=journal.Hours;
        var lifetime=hours==-1?P("退出时清除","Until exit","終了時に削除"):
            hours<0?P("最近 20 条","Last 20 entries","直近 20 件"):
            hours>=168?(hours/24).ToString()+P(" 天"," days"," 日"):
            hours+P(" 小时",hours==1?" hour":" hours"," 時間");
        string policy=hours==0?P("历史记录已关闭","History is off","履歴はオフです"):
            P("仅在本机保留   ·   ","On this device   ·   ","この端末のみ   ·   ")+lifetime;
        var retention=ActionButton(stack,policy+"   ›",SettingsPage);
        retention.HorizontalAlignment=HorizontalAlignment.Left;retention.Background=Brushes.Transparent;
        retention.Foreground=Brush("#56746B");retention.Padding=new Thickness(0,2,7,2);
        retention.ToolTip=P("更改保留期限","Change retention","保存期間を変更");
        if(journal.Failed)Line(stack,P("本地记录读写失败，请检查空间和权限。","History storage error. Check permissions and space.","履歴の読み書きに失敗しました。")).Foreground=Brush("#A44C29");
        if(journal.Items.Count==0) {
            var empty=Line(stack,P("暂无听写记录","No dictations yet","履歴はありません"),17);
            empty.HorizontalAlignment=HorizontalAlignment.Center;
            empty.Margin=new Thickness(0,84,0,10);empty.Foreground=Brush("#627671");
            return;
        }
        foreach(var item in journal.Items) {
            var card=new StackPanel();
            stack.Children.Add(new Border{BorderBrush=Brush("#E4EBE8"),BorderThickness=new Thickness(0,1,0,0),
                Padding=new Thickness(0,13,0,8),Margin=new Thickness(0,11,0,0),Child=card});
            var row=new DockPanel();card.Children.Add(row);
            var more=ActionButton(row,P("详情","Details","詳細"),null);
            DockPanel.SetDock(more,Dock.Right);more.Background=Brushes.Transparent;
            more.Foreground=Brush("#576F69");more.Margin=new Thickness(2,0,0,0);more.Padding=new Thickness(9,5,6,5);
            var copy=ActionButton(row,P("复制","Copy","コピー"),null);
            DockPanel.SetDock(copy,Dock.Right);copy.Margin=new Thickness(0);copy.Padding=new Thickness(11,5,11,5);
            var stamp=Line(row,new DateTime(item.At,DateTimeKind.Utc).ToLocalTime().ToString("MM/dd   HH:mm")+
                (item.Pending?P("   ·   未自动输入","   ·   Not inserted","   ·   未入力"):""),13);
            stamp.VerticalAlignment=VerticalAlignment.Center;
            stamp.Foreground=Brush(item.Pending?"#A54E2A":"#658079");
            var text=Line(card,item.Text,16);
            text.Foreground=Brush("#1E3631");text.LineHeight=26;
            text.TextTrimming=TextTrimming.CharacterEllipsis;text.MaxHeight=78;
            var details=new StackPanel{Visibility=Visibility.Collapsed};card.Children.Add(details);
            if(item.Raw!=item.Text){
                var original=Line(details,P("听写原文","Transcript","原文"),13);
                original.Foreground=Brush("#5C756F");original.Margin=new Thickness(0,10,0,2);
                var source=Line(details,item.Raw,14);source.Foreground=Brush("#5C756F");source.LineHeight=22;
            }
            var actions=new WrapPanel{Margin=new Thickness(0,6,0,0)};details.Children.Add(actions);
            var copied=Line(card,"",12);copied.Visibility=Visibility.Collapsed;
            Action<string,string> saveCopy=(value,label)=>{
                bool ok=CopyText(value,label);
                copied.Text=Label("VoiceStatus").Text;copied.Foreground=Brush(ok?"#087C66":"#A54E2A");
                copied.Visibility=Visibility.Visible;
            };
            copy.Click+=delegate{saveCopy(item.Text,"结果");};
            more.Click+=delegate{
                bool open=details.Visibility!=Visibility.Visible;
                details.Visibility=Visible(open);
                text.MaxHeight=open?Double.PositiveInfinity:78;
                more.Content=open?P("收起","Less","閉じる"):P("详情","Details","詳細");
                copied.Visibility=Visibility.Collapsed;
            };
            if(item.Raw!=item.Text)ActionButton(actions,P("复制原文","Copy original","原文コピー"),delegate{saveCopy(item.Raw,"原文");});
            ActionButton(actions,P("重新整理","Rewrite","再整理"),delegate{Rewrite(item);});
            var remove=ActionButton(actions,P("删除","Delete","削除"),delegate{
                if(item==current)ForgetCurrent();
                if(item==editing){ticket=null;editing=null;}
                journal.Items.Remove(item);journal.Save();History();
            });
            remove.Background=Brushes.Transparent;remove.Foreground=Brush("#984733");
        }
    }
    void Welcome(Map data)
    {
        welcomeData=data;welcoming=true;
        Button("Preferences").Visibility=Button("Journal").Visibility=Button("ExitApp").Visibility=Visibility.Collapsed;
        Get<ComboBox>("Locale").Visibility=Visibility.Collapsed;
        var stack=Page();
        Get<StackPanel>("SetupBrand").Visibility=Visibility.Collapsed;
        var welcome=new StackPanel{MaxWidth=410,Margin=new Thickness(0,32,0,20)};
        stack.Children.Add(welcome);
        welcome.Children.Add(new Image{Source=Get<Image>("Brand").Source,Width=54,Height=54,HorizontalAlignment=HorizontalAlignment.Center});
        var title=Line(welcome,"FewerKeys",30);title.TextAlignment=TextAlignment.Center;
        title.FontFamily=new FontFamily("Segoe UI");title.Margin=new Thickness(0,10,0,7);
        var note=Line(welcome,"选择语言    /    Choose language    /    言語を選択",15);
        note.TextAlignment=TextAlignment.Center;note.Foreground=Brush("#627873");note.Margin=new Thickness(0,2,0,20);
        foreach(string key in new[]{"zh","en","ja"}) {
            var b=ActionButton(welcome,key=="zh"?"简体中文":key=="ja"?"日本語":"English",delegate{ChangeLanguage(key);});
            b.FontSize=16;b.Height=52;b.BorderBrush=Brush("#DCE9E4");b.Background=Brush("#F4FAF7");
            b.Margin=new Thickness(0,5,0,5);
        }
    }
    void Plans(Map data)
    {
        Get<StackPanel>("SetupBrand").Visibility=Visibility.Visible;
        Get<ComboBox>("Locale").Visibility=Visibility.Visible;
        var stack=Page();
        if(data.ContainsKey("plans") && RenderPlans(stack,data,true))return;
        Line(stack,P("欢迎使用随口写","Welcome to FewerKeys","こえうちへようこそ"),25);
        var hw=(Map)data["hardware"];
        var installed=(Map)data["installed"];
        var amounts=(Map)data["downloads"];
        Func<string,bool> available=key=>((installed.ContainsKey(key)&&(bool)installed[key])||amounts.ContainsKey(key)) && (bool)hw["cuda"];
        bool can=available("4b");
        bool smart=(string)((Map)data["advice"])["suitable"]=="4b" && can;
        Line(stack,L.T((string)hw["gpu"])+"   ·   "+Memory(hw["ram_gib"])+P(" 内存"," RAM"," メモリ")+
            (hw["vram_gib"]==null?"":"   ·   "+Memory(hw["vram_gib"])+" VRAM"));
        var speech=(Map)data["speech"];
        var voice=(Map)speech["installed"];
        Func<string,string,string> cost=delegate(string s,string e){
            double n=(bool)voice[s]?0:(s=="0.6b"?0.850:2.185);
            if(!(bool)data["cached"])n+=0.018;
            if(amounts.ContainsKey(e)) {
                var token=System.Text.RegularExpressions.Regex.Match((string)amounts[e],@"\d+(\.\d+)?");
                if(token.Success)n+=Double.Parse(token.Value,System.Globalization.CultureInfo.InvariantCulture);
            }
            return n<=0?P("已安装","Installed","インストール済み"):"≈ "+n.ToString("0.00")+" GB";
        };
        var choices=new RadioButton[4];
        var titles=new[]{P("轻量模式","Light","軽量"),P("智能模式","Smart","スマート"),P("云端模式","Cloud","クラウド"),P("自定义模式","Custom","カスタム")};
        var details=new[]{P("本地转写 · 普通电脑也可使用","Local dictation, CPU supported","ローカル文字起こし · CPU 対応"),
            can?P("本地识别 + 4B 整理","Local speech + 4B editing","ローカル認識 + 4B 整理"):P("需要 NVIDIA 和 CUDA","NVIDIA CUDA required","NVIDIA CUDA が必要"),
            P("本地转写，下一步配置 API，确认后才发送文字","Local speech. Configure and confirm API before sending text.","端末で認識。API の設定と確認後のみテキストを送信"),
            P("分别选择语音和文字模型","Choose speech and editing models","音声・編集モデルを選択")};
        for(int i=0;i<4;i++) {
            var card=new StackPanel{Margin=new Thickness(9,0,0,0)};
            var row=new RadioButton{Content=card,GroupName="plans",VerticalContentAlignment=VerticalAlignment.Center,
                IsEnabled=i!=1||can,IsChecked=i==(smart?1:0),HorizontalContentAlignment=HorizontalAlignment.Stretch};
            var border=new Border{Background=Brush("#F2F7F5"),Padding=new Thickness(18,7,8,7),
                Margin=new Thickness(0,6,0,0),Child=row,CornerRadius=new CornerRadius(12)};
            row.Checked+=delegate{border.Background=Brush("#DEF3EA");};
            row.Unchecked+=delegate{border.Background=Brush("#F2F7F5");};
            if(row.IsChecked==true)border.Background=Brush("#DEF3EA");
            stack.Children.Add(border);
            Line(card,titles[i]+(i==(smart?1:0)?P("  ·  推荐","  ·  Recommended","  ·  おすすめ"):"")+
                (i==3 || !row.IsEnabled?"":"    "+cost("0.6b",i==1?"4b":"raw")),16).FontWeight=FontWeights.SemiBold;
            Line(card,details[i],13);
            choices[i]=row;
        }
        var custom=new WrapPanel{Visibility=Visibility.Collapsed};stack.Children.Add(custom);
        var rec=new ComboBox{ItemsSource=new[]{"Qwen3-ASR 0.6B","Qwen3-ASR 1.7B"},SelectedIndex=0,Width=195,Height=32,Margin=new Thickness(0,6,12,4)};
        var names=new[]{"raw","4b","7b","14b"}.Where(k=>k=="raw"||available(k)).ToArray();
        var labels=names.Select(k=>k=="raw"?P("仅转写","Raw","文字起こし"):k=="7b"?"Qwen2.5 7B":"Qwen3 "+k.ToUpperInvariant()).ToArray();
        var edit=new ComboBox{ItemsSource=labels,SelectedIndex=0,Width=170,Height=32,Margin=rec.Margin};
        custom.Children.Add(rec);custom.Children.Add(edit);
        var total=Line(custom,cost("0.6b","raw"));
        SelectionChangedEventHandler updateTotal=delegate{total.Text=cost(rec.SelectedIndex==0?"0.6b":"1.7b",names[edit.SelectedIndex]);};
        rec.SelectionChanged+=updateTotal; edit.SelectionChanged+=updateTotal;
        choices[3].Checked+=delegate{custom.Visibility=Visibility.Visible;};
        choices[3].Unchecked+=delegate{custom.Visibility=Visibility.Collapsed;};
        Line(stack,P("从 GitHub、Hugging Face 和 ModelScope（备用）下载。最近 20 条文字在本机加密保留 24 小时，可在设置中更改。",
            "Downloads from GitHub, Hugging Face or the ModelScope mirror. Up to 20 entries are encrypted locally for 24 hours. Change this in Settings.",
            "GitHub、Hugging Face、ModelScope（予備）から取得。履歴は最大20件を端末内に暗号化して24時間保存。設定で変更できます。"),13);
        var actions=new WrapPanel();stack.Children.Add(actions);
        ActionButton(actions,P("上一步","Back","戻る"),delegate{Welcome(data);});
        var start=ActionButton(actions,P("下载并开始使用","Download and start","ダウンロードして開始"),delegate{
            string s=choices[3].IsChecked==true && rec.SelectedIndex==1?"1.7b":"0.6b";
            string e=choices[3].IsChecked==true?names[edit.SelectedIndex]:choices[2].IsChecked==true?"api":choices[1].IsChecked==true?"4b":"raw";
            FinishPlan(); Send(new {op="plan",speech=s,editor=e});
        });
        start.Background=Brush("#07654F");start.Foreground=Brushes.White;
        start.FontWeight=FontWeights.SemiBold; start.Padding=new Thickness(20,11,20,11);
        if((bool)data["cached"])ActionButton(actions,P("沿用已安装模型","Use installed models","既存モデルを使う"),delegate{FinishPlan();Send(new{op="plan",keep=true});});
    }
    void FinishPlan()
    {
        ClosePage();
        Progress(P("正在准备…","Getting ready…","準備中…"),-1,false);
    }
}
