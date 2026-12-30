using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Map = System.Collections.Generic.Dictionary<string,object>;

internal sealed partial class Delivery
{
    internal bool KnownInput
    {
        get { return initial!=null && initial.Status==System.Threading.Tasks.TaskStatus.RanToCompletion &&
                initial.Result!=null && initial.Result.Length>0; }
    }
}

internal sealed partial class Panel
{
    Learning learning;
    CorrectionWatch correction;
    string learningApp, learningTicket;
    Entry countedEntry;
    string countedRoute;
    bool issueMarked, learnedHit, globalHit, evaluated;
    string modeForLearning, lastOutcome, lastOutcomeApp;
    string beforePersonal;
    MemoryRule[] offered=new MemoryRule[0], appliedRules=new MemoryRule[0];
    bool learningSkipped, penalizedTake, contextHit, correctionUndone;
    string takeScope;
    int takeDay;
    bool LearningActive { get { return learning!=null && learning.Enabled && !learning.Failed; } }

    void CountLocal(string key)
    {
        if(LearningActive) learning.Count(key);
    }

    void StopLearningWatch(bool discard=false)
    {
        if(correction!=null){
            if(discard)correction.Discard();else correction.Stop();
        }
        if(learningTicket!=null && listening && output!=null && !exiting)
            Send(new {op="speechHints",ticket=learningTicket,words=new string[0]});
        learningApp=learningTicket=modeForLearning=beforePersonal=null;
        learnedHit=globalHit=evaluated=false;
        learningSkipped=penalizedTake=contextHit=correctionUndone=false;
        offered=appliedRules=new MemoryRule[0];
        takeScope=null;
        countedEntry=null;
        countedRoute=null;
        if(discard)lastOutcome=lastOutcomeApp=null;
    }

    static bool Flag(Map frame,string key)
    {
        return frame.ContainsKey(key) && Object.Equals(frame[key],true);
    }
    bool CanCheckEditor(Map data)
    {
        return LearningActive && learning.Apps.Count!=0 && !padTarget &&
            data.ContainsKey("learnMode") && (Object.Equals(data["learnMode"],"raw") ||
                Object.Equals(data["learnMode"],"local"));
    }
    static bool LocalTarget(string path)
    {
        try{return !CorrectionWatch.Blocked(path) && new DriveInfo(path).DriveType==DriveType.Fixed;}
        catch{return false;}
    }

    void BeginPersonal(Map data)
    {
        if(!LearningActive || !data.ContainsKey("learnTicket") || !data.ContainsKey("learnMode"))return;
        learningTicket=data["learnTicket"] as string;
        modeForLearning=data["learnMode"] as string;
        if(learningTicket==null || (modeForLearning!="local" && modeForLearning!="raw"))return;
        if(padTarget)learningApp="@pad";
        else if(recordingTarget!=null && (CanCheckEditor(data) || learning.CanApply("@global"))) {
            string path=Delivery.EditorPath(recordingTarget);
            if(LocalTarget(path)){
                // No path is retained for an editor the user has not authorized.
                learningApp=learning.Apps.FirstOrDefault(p=>String.Equals(path,p,StringComparison.OrdinalIgnoreCase)) ?? "@global";
            }
        }
        if(learningApp==null || !learning.CanApply(learningApp) || modeForLearning!="local" ||
           (!padTarget && !journal.PasteAll))return;
        if(padTarget){SendLocalHints();return;}
        string take=learningTicket;
        var delay=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(180)};
        delay.Tick+=delegate{
            delay.Stop();
            if(take==learningTicket && listening && LearningActive && recordingTarget!=null &&
               recordingTarget.KnownInput && recordingTarget.Matches() && MatchesApp(recordingTarget))
                SendLocalHints();
        };
        delay.Start();
    }
    void SendLocalHints()
    {
        // Only explicit fixed words may bias Qwen ASR. The local text editor
        // selects relevant suggestions after recognition, including SenseVoice.
        var terms=speechSize=="sense"?new string[0]:learning.Words(learningApp).Take(64).ToArray();
        offered=learning.Hints(learningApp).Take(64).ToArray();
        var style=learning.StyleFor(learningApp);
        if(terms.Length!=0 || offered.Length!=0 || style!="default")
            Send(new {op="speechHints",ticket=learningTicket,words=terms,style=style,
                pairs=offered.Select(r=>new[]{r.Before,r.After}).ToArray()});
    }

    bool AllowedHere()
    {
        return LearningActive && learningApp!=null && learningApp!="@global" && learning.Allows(learningApp) &&
            (learningApp=="@pad" || LocalTarget(learningApp));
    }

    bool SameTake(Map data)
    {
        return LearningActive && learningTicket!=null && data.ContainsKey("learnTicket") &&
               Object.Equals(data["learnTicket"],learningTicket);
    }
    bool MatchesApp(Delivery editor)
    {
        var path=Delivery.EditorPath(editor);
        return LocalTarget(path) && (learningApp=="@global" ||
            String.Equals(learningApp,path,StringComparison.OrdinalIgnoreCase));
    }
    bool SameEditor(bool pad)
    {
        if(pad || learningApp=="@pad")return pad && learningApp=="@pad";
        return target!=null && target.SameHandles(recordingTarget) && recordingTarget.KnownInput &&
               target.Matches() && MatchesApp(target);
    }

    void ApplyPersonal(Map data,ref string text,ref string original,bool pad)
    {
        if(!SameTake(data) || !Flag(data,"localEdit") || learningApp==null ||
           !learning.CanApply(learningApp) || !SameEditor(pad))return;
        evaluated=true;
        MemoryRule[] matches;
        string adjusted=learning.Apply(learningApp,text,out matches);
        if(String.IsNullOrWhiteSpace(adjusted))return;
        // A confirmed suggestion counts only when input and output prove
        // the exact change. Never use a free-form model reason as a receipt.
        var inverse=text;
        var used=new System.Collections.Generic.List<MemoryRule>();
        if(original!=null && data.ContainsKey("softHits") && data["softHits"] is string){
            foreach(string code in ((string)data["softHits"]).Split(',')){
                int index;
                if(!Int32.TryParse(code,out index) || index<0 || index>=offered.Length)continue;
                var rule=offered[index];
                if(!learning.IsActive(rule) || used.Contains(rule) ||
                   !SingleWord(original,rule.Before) || original.Contains(rule.After) ||
                   !SingleWord(text,rule.After) || text.Contains(rule.Before) ||
                   !SingleWord(adjusted,rule.After) || adjusted.Contains(rule.Before))continue;
                used.Add(rule);
                inverse=inverse.Replace(rule.After,rule.Before);
            }
        }
        contextHit=used.Count!=0;
        used.AddRange(matches);
        if(used.Count==0 || inverse==adjusted)return;
        appliedRules=used.ToArray();
        beforePersonal=inverse;
        learnedHit=true;
        globalHit=used.Any(r=>r.Global);
        if(original==null)original=text;
        text=adjusted;
    }

    static string FailureGroup(string code)
    {
        switch(code) {
            case "F01": case "F02": case "F03": case "F04": case "F05": return "focusFailure";
            case "C01": case "C02": return "clipboardFailure";
            case "S01": case "S02": return "dispatchFailure";
            default:return null;
        }
    }
    void RecordPersonal(Map data,bool pad,bool failed,string code=null)
    {
        if(!SameTake(data) || current==null)return;
        countedEntry=current;
        countedRoute=code=="S10"?"pasteIssue":code=="S11" || code=="S12"?"typingIssue":null;
        issueMarked=false;
        takeDay=learning.DayIndex;
        bool api=modeForLearning=="api";
        bool authorized=!api && AllowedHere();
        string scope=authorized?learningApp:null;
        takeScope=scope;
        bool eligible=authorized && !failed;
        bool attempt=eligible && SameEditor(pad);
        string skip=failed?"p10Failure":api?"p10Api":!authorized?"p10Denied":!attempt?"badTarget":null;
        bool smart=Flag(data,"localEdit");
        learning.Track(scope,takeDay,"dictation","p10",!api?"p10Local":null,skip,
            Flag(data,"aiRequested")?"ai":null,Flag(data,"aiFallback")?"fallback":null,
            failed?"failure":pad?null:"unverified",failed?FailureGroup(code):null,
            eligible?"eligible":null,attempt?"attempt":null,
            smart?"localResult":null,smart && code=="S11"?"typedOnly":null,
            Flag(data,"noiseUsed")?"noiseUsed":null,Flag(data,"styleUsed")?"styleUsed":null,
            smart && data.ContainsKey("softSelected")?"contextUsed":null,contextHit?"contextChanged":null,
            Flag(data,"personalHintsUsed")?"hinted":null,evaluated?"checked":null,
            learnedHit?"hit":null,globalHit?"globalHit":null,
            learnedHit && !failed?"sentHit":null, learnedHit && scope==null?"globalOnly":null);
        lastOutcomeApp=scope;
        lastOutcome=skip??"attempt";
        if(!attempt || !LearningActive)return;

        string initial=pad?current.Text:Delivery.Inline(current.Text);
        Action<string> accept,signal;
        ObservationHandlers(pad,smart,initial,out accept,out signal);
        if(pad && padSnapshot!=null)
            correction.Pad(Get<TextBox>("Pad"),padEnd-padSnapshot.Length,padSnapshot.Length,padSnapshot,accept,signal);
        else if(!pad)
            correction.External(recordingTarget,learningApp,initial,accept,signal);
        else signal("unmatched");
    }

    void ObservationHandlers(bool pad,bool smart,string initial,out Action<string> accept,out Action<string> signal)
    {
        var item=current;
        string app=learningApp,take=learningTicket;
        bool hit=learnedHit;
        string prior=hit?(pad?beforePersonal:Delivery.Inline(beforePersonal)):null;
        if(correction==null)correction=new CorrectionWatch(window.Dispatcher);
        bool bound=false,ended=false,edited=false;
        int day=takeDay;
        Func<bool> live=()=>!learningSkipped && learningTicket==take && learningApp==app && current==item && AllowedHere();
        signal=delegate(string status) {
            if(!live() || ended)return;
            if(status=="bound"){
                if(bound)return;
                bound=true;
                learning.Track(app,day,"bound",hit?"verifiedHit":null);
            }else{
                ended=true;
                if(status=="edited" && bound){edited=true;return;}
                if(status=="edited" || (!bound && status=="quiet"))status="unstable";
                learning.Track(app,day,status,bound && correction.ReceivedSignal?"signal":null);
            }
            lastOutcome=status;
            PersonalNotice();
        };
        accept=delegate(string final) {
            if(!live() || !edited)return;
            edited=false;
            int priorReady=learning.Rules.Count(r=>!r.Approved && learning.Ready(r));
            if(hit){
                var reverted=final==prior ? appliedRules :
                    appliedRules.Where(r=>r.Kind=="word" && SingleWord(initial,r.After) &&
                        initial.Replace(r.After,r.Before)==final).ToArray();
                penalizedTake=learning.Penalize(reverted,take)>0;
            }
            string outcome=learning.Learn(app,item.Raw,initial,final,smart,take);
            bool ready=learning.Rules.Count(r=>!r.Approved && learning.Ready(r))>priorReady;
            learning.Track(app,day,"signal","seenEdit",outcome=="candidate"?"newWord":outcome,
                ready?"readyNow":null,hit?"changedHit":null,hit && final==prior?"reversedHit":null);
            lastOutcome=ready?"readyNow":outcome;
            PersonalNotice();
        };
    }

    // A local invitation, never consent to transmit. A repeat event is a
    // signal to ask for context, not proof that AI got the text wrong.
    bool FeedbackDue()
    {
        if(!LearningActive || learning.NeverAsk || DateTime.UtcNow.Ticks<learning.NextAskUtc)return false;
        if(learning.Total("pasteIssue",7)>=3 || learning.Total("typingIssue",7)>=3)return true;
        return learning.Total("dictation",30)>=20 && (learning.Total("issue",7)>=3 ||
               learning.Total("failure",7)>=3 || learning.Total("fallback",7)>=3);
    }
    void PostponeFeedback(bool never)
    {
        if(learning==null || learning.Failed)return;
        learning.NeverAsk=never;
        learning.NextAskUtc=DateTime.UtcNow.AddDays(30).Ticks;
        learning.Save();
        PersonalNotice();
    }

    void RefreshLearningStatus()
    {
        if(learning==null)return;
        RefreshLearningBar();
        var state=Button("LearningState");
        state.Visibility=Visibility.Visible;
        state.Foreground=Brush(learning.Failed?"#A14424":"#637874");
        state.Content=(learning.Failed?P("学习异常","Storage error","保存エラー"):
            !LearningActive?P("学习已关","Learning off","学習オフ"):
            learning.Apps.Count==0?P("仅试写框","Pad only","試し入力のみ"):
            String.Format(P("已授权 {0} 个应用","{0} allowed","{0} アプリを許可"),learning.Apps.Count));
        state.ToolTip=P("查看学习范围与诊断","Check permissions and diagnostics","学習の対象と診断");
    }

    void PersonalNotice()
    {
        RefreshLearningStatus();
        RefreshLearningFlag();
        var box=Get<StackPanel>("PersonalNotice");
        box.Visibility=Visibility.Collapsed;
        box.Children.Clear();
        if(listening || setup || welcoming || editing!=null || exiting)return;
        if(learning!=null && learning.Failed){
            ActionButton(box,P("本机学习读写失败，已暂停。查看设置","Learning paused after a storage error. View settings.","学習データの保存エラー。設定を確認"),LearningPage);
            box.Visibility=Visibility.Visible;
        }
        if(!LearningActive)return;
        ShowCoverageWarning(box);
        int pending=learning.Rules.Count(r=>!r.Approved && learning.Ready(r));
        if(pending>0) {
            var review=ActionButton(box,P("有 "+pending+" 项个人习惯待确认","Review "+pending+" suggested preferences",
                pending+" 件の候補を確認"),LearningRules);
            review.HorizontalAlignment=HorizontalAlignment.Left;
        }
        if(FeedbackDue()){
            Line(box,P("近一周有同类问题反复出现。愿意看看可反馈的统计吗？不会自动发送。",
                "A problem recurred this week. Review the counts? Nothing is sent automatically.",
                "今週、同じ問題が繰り返されました。統計を確認しますか？ 自動送信はしません。"));
            var row=new WrapPanel(); box.Children.Add(row);
            ActionButton(row,P("查看统计","Review counts","統計を見る"),delegate{PostponeFeedback(false);LearningFeedbackPage();});
            ActionButton(row,P("30 天后再说","Later (30 days)","30 日後に"),delegate{PostponeFeedback(false);});
            ActionButton(row,P("不再提醒","Don't ask again","今後は表示しない"),delegate{PostponeFeedback(true);});
        }
        if(box.Children.Count>0)box.Visibility=Visibility.Visible;
    }

    string FeedbackSummary()
    {
        // The entire export schema is here. Never serialize the private state into a report.
        var report=new StringBuilder(P("随口写 · 近 30 天的次数","FewerKeys · Counts over 30 days","こえうち · 直近30日間の回数"));
        Action<string,string> add=(key,label)=>report.AppendLine().Append(label).Append("  ").Append(learning.Total(key,30));
        add("dictation",P("有转写结果","Transcribed","文字起こし"));
        add("ai",P("请求整理","AI requested","AI 整理要求"));
        add("fallback",P("未直接采用 AI 整理","No automatic AI result","AI 結果の未適用"));
        add("failure",P("未能完整输入","Incomplete delivery","入力未完了"));
        add("focusFailure",P("其中，焦点或输入框检查失败","Field or focus check failed","入力先の確認に失敗"));
        add("clipboardFailure",P("其中，剪贴板不可用或变化","Clipboard unavailable or changed","クリップボードの問題"));
        add("dispatchFailure",P("其中，系统未完整接收","Incomplete system dispatch","入力要求の受付失敗"));
        add("unverified",P("已发往外部，未确认写入","External input dispatched, not confirmed","他アプリへの入力要求、反映未確認"));
        add("undo",P("请求恢复原文","Restore requests","原文復元の要求"));
        add("retry",P("请求重新整理","Rewrite requests","再整理の要求"));
        add("copy",P("手动复制","Manual copies","手動コピー"));
        add("edited",P("检测到修改","Edits observed","検出した修正"));
        add("reverted",P("改回原文","Reverted to transcript","原文への修正"));
        add("issue",P("主动标记问题","Flagged by user","手動の問題マーク"));
        add("pasteIssue",P("其中，提交粘贴后标记","Flagged after a paste request","貼り付け要求後のマーク"));
        add("typingIssue",P("其中，逐字输入后标记","Flagged after typing","一文字ずつ入力後のマーク"));
        report.AppendLine().Append(P("个性化和降噪","Personalization and noise reduction","個人設定とノイズ低減"));
        add("contextUsed",P("提供有关词条","Relevant hints","語句の提示"));
        add("contextChanged",P("语境建议匹配到改字","Matching edits","候補と一致する修正"));
        add("styleUsed",P("应用风格","Style applied","文体の指定"));
        add("penalized",P("纠正被否决","Corrections rejected","修正の否認"));
        add("penaltyUndo",P("撤销降权或暂停","Penalties undone","優先度変更の取消"));
        add("cancelLearning",P("取消当次学习","Learning cancellations","今回の学習の取消"));
        add("undoCorrection",P("撤销个人纠正","Personal corrections undone","個人修正を取消"));
        add("sampleUndo",P("撤销学习样本","Samples undone","学習を取消"));
        add("continued",P("后续输入","Continued typing","追加入力"));
        add("noiseUsed",P("实际减弱嗡声","Hum filter applied","ハム音軽減を適用"));
        report.AppendLine().Append(P("输入和修正","Input and corrections","入力と修正"));
        add("p10",P("总结果","All results","結果数"));
        add("p10Denied",P("未授权或无法识别","No access or unknown target","対象外"));
        add("eligible",P("可观察","Eligible","確認対象"));
        add("bound",P("核实写入","Verified insertion","範囲確認"));
        add("signal",P("收到修改信号","Edit signal received","変更通知あり"));
        add("quiet",P("无修改信号","No edit signal","変更通知なし"));
        add("lost",P("观察中断","Interrupted","確認中止"));
        add("seenEdit",P("观察到修改","Edits observed","変更検出"));
        add("blocked",P("敏感或不适用","Sensitive or ineligible","機密・対象外"));
        add("rejected",P("未提取稳定改法","No stable rule","候補なし"));
        add("unsafe",P("安全检查未通过","Safety check failed","安全確認不可"));
        add("unmatched",P("片段不匹配","Unmatched insertion","範囲不一致"));
        add("unsupported",P("控件或格式不支持","Unsupported field or format","未対応の欄・形式"));
        add("unstable",P("修改不稳定","Unstable edit","不安定な修正"));
        add("newWord",P("新增候选","New candidates","新規候補"));
        add("evidence",P("重复证据","Repeated edits","追加の根拠"));
        add("readyNow",P("达标","Ready for review","承認待ち"));
        add("approval",P("仅本地启用","Local approvals","個別承認"));
        add("shareApproval",P("跨应用启用","Shared approvals","共通承認"));
        add("disableRule",P("停用规则","Rules paused","ルール停止"));
        add("flaggedHit",P("替换后标记问题","Flags after replacement","置換後の問題"));
        add("changedHit",P("纠正后又修改","Edited after replacement","置換後の変更"));
        add("checked",P("检查整理结果","Output checks","出力確認"));
        add("hit",P("发生替换","Rules applied","置換"));
        add("sentHit",P("发出纠正结果","Corrections sent","修正を出力"));
        add("verifiedHit",P("核实纠正写入","Corrections verified","修正を確認"));
        add("reversedHit",P("改回替换前","Changed back","修正を戻した"));
        add("dismissedHit",P("替换后请求恢复","Restore requested after correction","修正後の復元要求"));
        return report.ToString();
    }

    void ExportLearning(bool aggregateOnly)
    {
        if(learning==null || learning.Failed)return;
        // Freeze the approved preview before opening the modal file picker.
        string content=aggregateOnly?FeedbackSummary():json.Serialize(new {
            format="fewerkeys-private-v3", apps=learning.Apps,
            rules=learning.Rules.Select(r=>new {r.App,r.Kind,r.Before,r.After,r.Count,r.Approved,r.Global,r.Fixed,r.Mistakes,r.Paused}),
            report=FeedbackSummary()
        });
        var picker=new Microsoft.Win32.SaveFileDialog{
            AddExtension=true, OverwritePrompt=true,
            FileName=aggregateOnly?"FewerKeys-counts.txt":"FewerKeys-private.json",
            Filter=aggregateOnly?"TXT|*.txt":"JSON|*.json"};
        if(picker.ShowDialog(window)!=true)return;
        try {
            File.WriteAllText(picker.FileName,content,new UTF8Encoding(true));
        } catch(Exception) {
            MessageBox.Show(window,P("无法保存。请尝试其他位置。","Could not save. Try another folder.",
                "保存できませんでした。別の場所を選んでください。"),BrandName);
        }
    }
}
