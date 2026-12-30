using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

internal sealed partial class Panel
{
    // Uses a separate store, including a real save/reload. No real permissions,
    // counts or user text are touched by this fixture.
    static bool CheckRuleRoundTrip()
    {
        var root=Path.Combine(Path.GetTempPath(),"FewerKeys-check-"+Guid.NewGuid().ToString("N"));
        var demo=new Learning(root){Enabled=true};
        const string before="请打开飞叔应用。",after="请打开飞书应用。";
        try {
            for(int i=0;i<3;i++){
                string prefix=i==1?"现在":"";
                string result=demo.Learn("@pad",prefix+before,prefix+before,prefix+after,true,"test-"+i);
                if(result!=(i==0?"candidate":"evidence") || demo.Apply("@pad",before)!=before)return false;
                if(demo.Rules.Count!=1 || demo.Ready(demo.Rules[0])!=(i==2))return false;
            }
            if(demo.Learn("@pad",before,before,after,true,"test-2")!="duplicate")return false;
            var rule=demo.Rules.Single();
            rule.Approved=true;
            if(demo.Apply("@pad",before)!=before || demo.Hints("@pad",before).Single()!=rule ||
               demo.Words("@pad").Any() || demo.Hints("@global",before).Any())return false;
            rule.Fixed=true;
            if(demo.Apply("@pad",before)!=after || demo.Apply("@global",before)!=before)return false;
            rule.Global=true;
            demo.Track("@pad",demo.DayIndex,"eligible","bound","seenEdit");
            var read=new Learning(root);
            MemoryRule[] hits;
            if(read.Failed || read.Allows("@global") || read.Apply("@global",before,out hits)!=after ||
               hits.Length!=1 || hits[0].Count!=3 || read.Metric("@pad","seenEdit",1)!=1)return false;
            if(read.Penalize(hits,"test-feedback")!=1 || read.Apply("@pad",before)!=before ||
               !read.UndoPenalty("test-feedback") || read.Apply("@pad",before)!=after)return false;
            read.Enabled=false;
            return read.Apply("@pad",before)==before;
        } catch { return false; }
        finally {
            demo.Clear();
            try{if(Directory.Exists(root))Directory.Delete(root);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }

    void LearningCheckPage()
    {
        var page=LearningHeader(P("验证纠错","Test corrections","修正をテスト"),LearningPage);
        var first=LearningCard(page);
        bool ok=CheckRuleRoundTrip();
        Line(first,ok?P("模拟通过　建议与固定替换","Simulation passed   Suggestions and fixed rules","模擬テスト成功　候補と固定置換"):
                P("模拟失败，请检查本地存储","Simulation failed. Check local storage.","模擬テスト失敗。保存先をご確認ください。"),18)
            .Foreground=Brush(ok?"#07654F":"#A14424");
        Line(first,P("用临时词条「飞叔 → 飞书」检查学习、建议、手动固定、跨应用、加密重载和误改反馈。不调用 AI，不计入你的词典和统计。外部输入框需另外验证。",
            "A separate sample tests learning, suggestions, fixed rules, sharing, encrypted reload and feedback. No AI calls or changes to your data. External fields need their own test.",
            "一時サンプルで学習・候補・固定置換・共有・暗号化後の再読込・誤修正の処理を確認します。AI は呼び出さず、辞書や統計は変更しません。外部アプリは別に確認してください。"),13);
        var card=LearningCard(page);
        Line(card,P("试用已确认的规则","Try approved rules","承認済みルールを試す"),18);
        var choices=new[]{"@pad","@global"}.Concat(learning.Apps).ToArray();
        var pick=new ComboBox{Margin=new Thickness(0,4,0,8),Height=33,HorizontalAlignment=HorizontalAlignment.Left,MinWidth=180};
        foreach(var app in choices)pick.Items.Add(new ComboBoxItem{Content=app=="@global"?P("仅跨应用词条","Shared words only","共通の語句のみ"):AppName(app),ToolTip=app.StartsWith("@")?null:app});
        pick.SelectedIndex=0;card.Children.Add(pick);
        Line(card,P("输入替换前的短句，只在这里预览，不计入学习。","Enter a short phrase before correction. This preview is not learned.","修正前の文を入力してください。学習には使いません。"),13);
        var input=new TextBox{MaxLength=256,Padding=new Thickness(6),MinHeight=36,TextWrapping=TextWrapping.Wrap};
        card.Children.Add(input);
        var actions=LearningActions(card);
        var result=Line(card,"",15);
        ActionButton(actions,P("检查这句话","Check phrase","確認する"),delegate{
            if(!LearningActive){result.Text=P("本机学习已关闭。","Local learning is off.","学習はオフです。");return;}
            if(pick.SelectedIndex<0 || String.IsNullOrWhiteSpace(input.Text))return;
            MemoryRule[] hits;
            string outputText=learning.Apply(choices[pick.SelectedIndex],input.Text,out hits);
            var hints=learning.Hints(choices[pick.SelectedIndex],input.Text);
            string info=hits.Length>0 ? P("固定规则输出　","Fixed result   ","固定置換の結果　")+outputText : "";
            if(hints.Length>0){
                if(info.Length>0)info+="\n";
                info+=P("交给本地 AI 判断的词条，本次预览未调用模型。",
                    "Candidates for local AI. This preview does not run the model.",
                    "ローカル AI の判断候補です。このプレビューで AI は呼び出しません。");
                foreach(var hint in hints.Take(8))info+="\n"+hint.Before+"  →  "+hint.After;
            }
            result.Text=info.Length==0?P("未命中。检查词条、适用范围和敏感内容限制。","No match. Check approvals, scope and sensitive text.","該当なし。承認・対象と機密情報の制限をご確認ください。"):info;
        });
        input.TextChanged+=delegate{result.Text="";};
        pick.SelectionChanged+=delegate{result.Text="";};
        ActionButton(actions,P("候选与规则","Review rules","候補とルール"),LearningRules);
        Line(page,P("验证真实输入框","Check an actual field","実際の入力欄を確認"),18);
        Line(page,P("在已授权应用中听写一句普通短句，20 秒内改一个词，保持焦点停顿约 4 秒。打开本机报告，查看这个应用的「核实写入」与「检测到修改」是否都增加。未增加时不要继续等它学习。",
            "Dictate a short sentence in an allowed app. Change one word within 20 seconds and stay in the field for 4 seconds. In the local report, both verified insertions and edits for that app should increase.",
            "許可したアプリで短文を音声入力し、20秒以内に1語を直して同じ欄で4秒待ちます。端末内レポートで、そのアプリの範囲確認と修正検出が共に増えたか確認してください。"),14);
        var buttons=LearningActions(page);
        ActionButton(buttons,P("本机报告","Local report","端末内レポート"),LearningReport);
        ActionButton(buttons,P("允许的应用","Allowed apps","許可したアプリ"),LearningApps);
    }
}
