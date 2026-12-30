using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

internal sealed partial class Panel
{
    string LearningStatus(string key)
    {
        switch(key){
            case "penalized":return P("已降低该规则优先级或暂停使用","Rule deprioritized or paused","優先度を下げるか一時停止しました");
            case "continued":return P("继续输入，未学习追加内容","Continued typing ignored","追加入力は学習対象外");
            case "discarded":return P("已取消本次学习","Learning cancelled for this take","今回の学習を取消済み");
            case "correctionUndo":return P("已撤销个人纠正","Personal correction undone","個人修正を取消済み");
            case "p10Denied":return P("未授权或不适合回读","No access or ineligible target","未許可または対象外");
            case "p10Failure":return P("输入未完成","Delivery failed","入力未完了");
            case "p10Api":return P("API 整理不回读","API mode excluded","API 整理は対象外");
            case "attempt":return P("正在核对写入范围","Checking insertion","入力範囲を確認中");
            case "badTarget":return P("输入框身份未核实","Field identity not confirmed","入力先の確認失敗");
            case "bound":return P("已核实刚写入的文字，等待修改","Insertion verified, waiting for edits","入力確認済み、修正待ち");
            case "quiet":return P("观察结束，未收到修改信号","No change signal received","変更通知なし");
            case "lost":return P("已切换焦点或结束观察","Focus changed or observation stopped","入力先の変更または確認中止");
            case "unsupported":return P("不支持此控件、句长或格式","Unsupported field, length or format","未対応の欄・長さ・形式");
            case "unsafe":return P("已跳过，无法安全核对","Skipped for safety","安全のため対象外");
            case "unmatched":return P("未匹配到完整的听写片段","Could not match the insertion","入力範囲の不一致");
            case "busy":return P("上一次控件查询尚未结束","Previous field check still busy","前の確認が処理中");
            case "unstable":return P("输入范围或修改不稳定","Edit or range was unstable","修正範囲が不安定");
            case "candidate":return P("已提取新候选","New candidate","新規候補");
            case "evidence":return P("已累积修改证据","Another matching edit","修正の根拠を追加");
            case "readyNow":return P("有规则待确认","Ready for review","承認待ち");
            case "blocked":return P("已跳过敏感或不适合的片段","Sensitive or ineligible sample","機密情報または対象外");
            case "duplicate":return P("同一次听写，未重复计数","Duplicate ignored","重複のため無視");
            case "rejected":return P("检测到修改，无法确定稳定改法","Edit detected, no clear rule","修正を検出、候補なし");
            case "full":return P("候选已满，请清理","Review your full list","候補が上限に達しました");
            default:return P("本次启动尚无可报告的听写","No dictations this session","今回の起動後の記録なし");
        }
    }
    string AppName(string app)
    {
        return app=="@pad"?P("试写框","Pad","試し入力欄"):Path.GetFileName(app);
    }
    void ShowCoverageWarning(StackPanel box)
    {
        string warning=null;
        if(lastOutcome=="full")warning=LearningStatus("full");
        else if(lastOutcome=="p10Denied" && learning.Total("p10Denied",1)>=3)
            warning=P("有多次听写无法回读，检查允许的应用","Several dictations are outside learning. Check access.","学習対象外の入力が続いています。許可を確認");
        else if(lastOutcomeApp!=null && learning.Allows(lastOutcomeApp) &&
            learning.Metric(lastOutcomeApp,"quiet",1)>=5 && learning.Metric(lastOutcomeApp,"signal",1)==0)
            warning=P("今天多次没收到修改信号。如果改过字，请验证输入框","No edit signals today. If you edited, check the field.","変更通知がありません。修正した場合は入力欄をご確認ください");
        else if(lastOutcomeApp!=null && learning.Allows(lastOutcomeApp) &&
            learning.Metric(lastOutcomeApp,"eligible",1)>=3 && learning.Metric(lastOutcomeApp,"bound",1)==0)
            warning=P("此应用今天还未核实写入，查看原因","No verified insertion here today. Check why.","本日このアプリで入力を確認できません。詳細へ");
        if(warning!=null) {
            Button("LearningState").Foreground=Brush("#A14424");
            Button("LearningState").ToolTip=warning;
            var b=ActionButton(box,warning,lastOutcome=="p10Denied"?(Action)LearningApps:LearningReport);
            b.Foreground=Brush("#A14424"); b.HorizontalAlignment=HorizontalAlignment.Left;
        }
    }

    static string Ratio(int n,int total)
    {
        return total<=0?"—":n+" / "+total+"  ("+Math.Round(100.0*n/total,1)+"%)";
    }
    void LearningHealth(StackPanel page)
    {
        var card=new StackPanel();page.Children.Add(card);
        if(!LearningActive)Line(card,P("已关闭，不会观察或应用规则。","Off. No edits observed or rules applied.","オフの間は確認・適用しません。")).Foreground=Brush("#A14424");
        var latest=Line(card,"",14);
        latest.FontWeight=FontWeights.SemiBold;
        var filters=LearningActions(card);
        var selected=new ComboBox{Width=190,Margin=new Thickness(0,4,10,4),Height=32};
        var sources=new[]{null,"@pad"}.Concat(learning.Apps).ToArray();
        foreach(string app in sources)selected.Items.Add(new ComboBoxItem{
            Content=app==null?P("全部","All","全体"):AppName(app),ToolTip=app=="@pad"?null:app});
        selected.SelectedIndex=0;filters.Children.Add(selected);
        var period=new ComboBox{Width=106,Margin=new Thickness(0,4,10,4),Height=32};
        foreach(int n in new[]{1,7,30})period.Items.Add(String.Format(P("近 {0} 天","{0} days","{0}日間"),n));
        period.SelectedIndex=1;filters.Children.Add(period);
        var body=LearningCard(card);
        var details=PersonalDetails(card,P("更多指标与跳过原因","More metrics and skipped edits","詳細と対象外になった理由"));
        System.Windows.Automation.AutomationProperties.SetName(selected,P("筛选应用","Filter by app","アプリで絞り込み"));
        System.Windows.Automation.AutomationProperties.SetName(period,P("统计时段","Reporting period","集計期間"));
        Action refresh=delegate{
            latest.Text=!LearningActive?"":P("最近一次　","Latest   ","直近　")+
                (lastOutcomeApp==null?"":AppName(lastOutcomeApp)+" · ")+LearningStatus(lastOutcome);
            body.Children.Clear();details.Children.Clear();
            if(period.SelectedIndex<0 || selected.SelectedIndex<0)return;
            string app=sources[selected.SelectedIndex];
            int days=new[]{1,7,30}[period.SelectedIndex];
            Func<string,int> get=k=>learning.Metric(app,k,days);
            var section=body;
            Action<string,string> metric=(label,value)=>{
                var row=new DockPanel();section.Children.Add(row);
                var total=Line(row,value,14);
                total.Margin=new Thickness(12,4,0,5);
                total.FontWeight=FontWeights.SemiBold;total.Foreground=Brush("#172C29");
                DockPanel.SetDock(total,Dock.Right);
                Line(row,label,14).Foreground=Brush("#667975");
            };
            metric(P("核实写入","Verified insertions","範囲確認"),get("bound").ToString());
            metric(P("检测到修改","Edits detected","修正検出"),get("seenEdit").ToString());
            metric(P("新增候选","New candidates","新しい候補"),get("newWord").ToString());
            metric(P("达到确认条件","Ready for review","承認条件を満たした候補"),get("readyNow").ToString());
            metric(P("实际替换","Replacements","置換"),get("hit").ToString());
            if(get("eligible")>0 && get("bound")==0)
                Line(body,P("还未核实写入。请在这个应用的普通输入框内测试。","No verified insertion yet. Try a standard text field.","入力未確認です。通常の入力欄でお試しください。"),14).Foreground=Brush("#A14424");
            section=details;
            metric(P("核实写入 / 可观察","Verified / eligible","範囲確認 / 確認対象"),Ratio(get("bound"),get("eligible")));
            metric(P("检测到修改 / 核实写入","Edits seen / verified","修正検出 / 確認済み"),Ratio(get("seenEdit"),get("bound")));
            metric(P("新增候选 / 重复证据 / 达标","New / repeated / ready","新規 / 追加 / 承認待ち"),get("newWord")+" / "+get("evidence")+" / "+get("readyNow"));
            metric(P("本次提供词条 / 匹配到改字","Hinted / matched changes","語句提示 / 修正一致"),get("contextUsed")+" / "+get("contextChanged"));
            metric(P("实际替换 / 检查整理结果","Replacements / checks","置換 / 確認"),Ratio(get("hit"),get("checked")));
            PersonalNote(details,P("可观察指已授权且未报告输入失败。","Eligible means authorized with no reported delivery error.",
                "確認対象は許可済みで入力エラーが報告されていない場合です。"));
            metric(P("听写结果 / 其中输入失败","Results / delivery failures","認識結果 / 入力失敗"),get("p10")+" / "+get("p10Failure"));
            if(app==null){
                metric(P("未授权或目标不明 / API","Unavailable targets / API","未許可・不明 / API"),get("p10Denied")+" / "+get("p10Api"));
                metric(P("无转写结果的错误","Errors before a result","認識結果なしのエラー"),get("noText").ToString());
            }
            metric(P("收到修改信号 / 核实写入","Change signals / verified","変更通知 / 範囲確認"),Ratio(get("signal"),get("bound")));
            metric(P("观察结束无信号 / 中途停止","No signal / stopped early","通知なし / 途中終了"),get("quiet")+" / "+get("lost"));
            if(app==null)metric(P("启用本地 / 跨应用 / 停用","Enable here / share / disable","個別 / 共通 / 停止"),get("approval")+" / "+get("shareApproval")+" / "+get("disableRule"));
            metric(P("已提供语音词表 / 检查整理结果","ASR hints / output checks","音声ヒント / 整理の確認"),get("hinted")+" / "+get("checked"));
            metric(P("撤销纠正 / 撤销学习样本","Correction / sample undos","修正取消 / 学習取消"),get("undoCorrection")+" / "+get("sampleUndo"));
            metric(P("应用风格 / 实际降噪","Style / hum filtered","文体 / ハム音軽減"),get("styleUsed")+" / "+get("noiseUsed"));
            metric(P("续写跳过 / 规则降权或暂停","Continuations / penalties","追加入力 / 優先度を低下"),get("continued")+" / "+get("penalized"));
            metric(P("取消本次学习 / 其中撤销降权","Cancellations / of which penalties undone","学習取り消し / うち優先度の復元"),get("cancelLearning")+" / "+get("penaltyUndo"));
            metric(P("其中跨应用词条 / 发出纠正结果","Shared word hits / sent","共通語句の適用 / 出力"),get("globalHit")+" / "+get("sentHit"));
            metric(P("核实纠正已写入 / 随后再编辑","Verified fixes / re-edited","修正を確認 / 再編集"),get("verifiedHit")+" / "+get("changedHit"));
            metric(P("标记问题 / 其中替换过","Flags / after replacement","問題マーク / 置換あり"),get("flagged")+" / "+get("flaggedHit"));
            metric(P("改回替换前 / 请求恢复原文","Changed back / restore requested","置換前に戻した / 原文に復元要求"),get("reversedHit")+" / "+get("dismissedHit"));
            if(app==null && get("globalOnly")>0)
                metric(P("只应用词条，不回读","Shared rule, no readback","語句適用のみ・確認なし"),get("globalOnly").ToString());
            if(get("typedOnly")>0)metric(P("逐字输入未参与替换","Typing bypassed rules","一文字入力で置換なし"),get("typedOnly").ToString());
            foreach(string k in new[]{"badTarget","busy","unsafe","unsupported","unmatched","unstable","blocked","rejected","duplicate","full"})
                if(get(k)>0)metric(LearningStatus(k),get(k).ToString());
            if(days==7){
                metric(P("上周核实写入 / 可观察","Previous week verified / eligible","前週の範囲確認 / 確認対象"),Ratio(learning.Metric(app,"bound",7,7),learning.Metric(app,"eligible",7,7)));
                metric(P("上周替换 / 检查整理结果","Previous week hits / checks","前週の置換 / 確認"),Ratio(learning.Metric(app,"hit",7,7),learning.Metric(app,"checked",7,7)));
            }
        };
        selected.SelectionChanged+=delegate{refresh();};
        period.SelectionChanged+=delegate{refresh();};
        ActionButton(filters,P("刷新","Refresh","更新"),refresh);
        refresh();
        PersonalNote(card,P("只统计开启学习的时段。部分修改可能漏检，替换次数不能代表准确率。",
            "Counts cover learning sessions only. Some edits can be missed. Replacements do not measure accuracy.",
            "学習中のみ集計します。検出漏れもあり、適用回数は精度を示しません。"));
        var actions=LearningActions(card);
        ActionButton(actions,P("验证纠错","Test corrections","修正をテスト"),LearningCheckPage);
        ActionButton(actions,P("允许的应用","Allowed apps","許可したアプリ"),LearningApps);
        ActionButton(actions,P("候选与规则","Review rules","候補とルール"),LearningRules);
    }
}
