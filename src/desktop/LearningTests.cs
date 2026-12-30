using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

// Called only by the offline desktop self-test, never against the user's storage.
internal static class LearningTests
{
    const string Pad = "@pad", App = @"C:\Sample\Writer.exe", Other = @"C:\Other\Writer.exe";
    const string Before = "项目叫 Few Keys，今天发给你。", After = "项目叫 FewerKeys，今天发给你。";

    static void Check(bool value,string test)
    {
        if (!value) throw new InvalidOperationException("Learning self-test: "+test);
    }

    static void Three(Learning store,string app,string a,string b,bool smart)
    {
        foreach (string prefix in new[] { "", "现在", "" })
            store.Learn(app,prefix+a,prefix+a,prefix+b,smart,Guid.NewGuid().ToString("N"));
    }

    static string ReadState(string file)
    {
        var bytes = ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(bytes);
    }

    static void CheckP10(string dir,string file)
    {
        const string All="@global", A="请打开飞叔应用", B="请打开飞书应用";
        var s=new Learning(dir);
        s.Enabled=true; s.Apps.Add(App); s.Apps.Add(Other);
        s.Track(App,s.DayIndex,"bound","attempt","eligible","p10");
        s.Track("@global",s.DayIndex,"p10");
        Check(!s.CanApply(All) && !s.Allows(All) && !s.CanApply(null) &&
              s.Learn(All,A,A,B,true,"unknown")=="blocked","global is not observation permission");
        Check(s.Learn(App,A,A,B,true,"private_take_token")=="candidate","first vote");
        Check(s.Learn(App,A,A,B,true,"private_take_token")=="duplicate","repeated ticket");
        s=new Learning(dir);
        Check(s.Metric(App,"bound")==1 && s.Metric(Other,"bound")==0 &&
              s.Metric("@global","p10")==0 && s.Metric(null,"p10")==2 &&
              s.Total("eligible",1)==1 && s.Total("bound",30)==1,"daily counts after reopen");
        Check(!s.Failed && s.Learn(Pad,A,A,B,true,"private_take_token")=="duplicate" &&
              s.Total("edited",7)==1,"ticket replay after restart and target change");
        Check(s.Learn(App,A+"。",A+"。",B+"。",true,"take2")=="evidence" &&
              s.Learn(App,A,A,B,true,"take3")=="evidence","same context votes");
        MemoryRule pair=s.Rules.Single();
        pair.Approved=pair.Global=true; // simulate a premature approval
        Check(pair.Count==3 && s.Contexts(pair)==1 && !s.Ready(pair) && !s.CanApply(All) &&
              s.Apply(App,A)==A && !s.Words(App).Any(),"same sentence cannot approve");
        pair.Approved=pair.Global=false;
        Check(s.Learn(App,"嗯，昨天请打开飞叔应用。","昨天请打开飞叔应用。","昨天请打开飞书应用。",true,"take4")=="evidence" &&
              s.Contexts(pair)==2 && s.Ready(pair) && !s.CanApply(All) && s.Apply(App,A)==A,
              "new context retained after unrelated cleanup, still not approved");
        pair.Approved=true;
        Check(s.Apply(App,A)==A && s.Hints(App,A).Single()==pair && !s.Hints(Other,A).Any() &&
              !s.Words(App).Any() && !s.Hints(App,"你好世界").Any(),"approval is contextual by default");
        pair.Fixed=true;
        Check(s.Apply(App,A)==B && s.Apply(Pad,A)==A && s.Apply(Other,A)==A &&
              !s.CanApply(All) && !s.Words(All).Any(),"local defaults");
        pair.Global=true;
        Three(s,Pad,"测试结束。","测试结束",true);
        var mark=s.Rules.Single(r=>r.Kind=="style");
        mark.Approved=mark.Global=true;
        s.Save();
        Check(!mark.Global && s.CanApply(All) && !s.Allows(All) && !s.CanApply("not-authorized.exe") &&
              s.Apply(Pad,A+"。")==B && s.Apply(Other,A+"。")==B+"。" &&
              s.Apply(All,A+"。")==B+"。" && s.Words(All).Single()=="飞书","global word, local punctuation");
        MemoryRule[] hit;
        Check(s.Apply(Pad,A+"和飞叔。",out hit)==B+"和飞书" && hit.Length==2 && hit.Contains(pair) &&
              hit.Contains(mark),"one hit per distinct rule");
        Check(s.Apply(All,B,out hit)==B && hit.Length==0 &&
              s.Apply(All,"密码"+A,out hit)=="密码"+A && hit.Length==0,"no false positive hit");
        string state=ReadState(file), words=new JavaScriptSerializer().Serialize(s.Rules);
        Check(!state.Contains("打开") && !state.Contains("private_take_token") && !state.Contains("昨天") &&
              !words.Contains("Samples") && !words.Contains("LegacyApproval") && !words.Contains("LocalKey") &&
              !words.Contains("Contexts"),"no text or ticket retention, no tags in export");
        s=new Learning(dir);
        Check(!s.Failed && s.Contexts(s.Rules.Single(r=>r.Kind=="word"))==2 && s.Apply(All,A)==B &&
              s.RunCases().Count==2 && s.RunCases().Values.All(v=>v),"global preference reopened and checked");
        s.Enabled=false;
        Check(!s.CanApply(All) && s.Apply(All,A)==A && !s.Words(All).Any(),"disable global application");
        s.Enabled=true;
        // A locally approved application-specific rule with a different output
        // blocks the shared alternative only in that destination.
        Three(s,App,"请检查 codex 内容","请检查 Codex 内容",true);
        Three(s,Other,"请查看 codex 内容","请查看 CODEX 内容",true);
        var shared=s.Rules.Single(r=>r.After=="Codex");
        shared.Approved=shared.Global=shared.Fixed=true;
        var local=s.Rules.Single(r=>r.After=="CODEX");
        local.Approved=true;
        Check(s.Apply(Other,"codex",out hit)=="codex" && hit.Length==0 &&
              s.Apply(All,"codex")=="Codex" && !s.Words(Other).Contains("Codex") && !s.IsActive(local),
              "conflict isolated to the target where it exists");
        local.Global=true;
        Check(s.Apply(All,"codex")=="codex" && !s.Words(All).Contains("Codex") &&
              s.RunCases().Values.Count(v=>!v)==2,"global conflict is visible");
        s.Apps.Remove(App); s.Save();
        Check(s.Metric(App,"bound")==0 && s.Metric(null,"bound")==1 &&
              !ReadState(file).Contains("Sample") && s.Apply(All,A)==A &&
              !s.Words(All).Contains("飞书") && !ReadState(file).Contains("飞书"),
            "revocation discards contributed global rule");
        s.Clear();
    }

    static void CheckP11(string dir,string file)
    {
        const string all="@global",heard="请打开威信消息。",intended="请打开微信消息。";
        const string unrelated="他在团队里很有威信。";
        var s=new Learning(dir){Enabled=true};
        s.Apps.Add(App);
        s.Apps.Add(Other);
        Check(s.StyleFor(App)=="default" && !s.SetStyle(all,"concise") &&
              !s.SetStyle(App,"custom free text") && s.SetStyle(App,"formal") &&
              s.SetStyle(Pad,"concise") && s.SetStyle(Other,"faithful"),"known style per allowed target");
        s=new Learning(dir);
        Check(s.StyleFor(App)=="formal" && s.StyleFor(Other)=="faithful" &&
              s.StyleFor(Pad)=="concise" && s.StyleFor(all)=="default" &&
              s.SetStyle(Other,"default") && s.StyleFor(Other)=="default","style scope and reload");

        int day=s.DayIndex;
        Check(s.Learn(App,heard,heard,intended,true,"remove")=="candidate","undo candidate captured");
        s.Track(App,day,"signal","seenEdit","newWord");
        Check(s.CanUndoSample("remove") && !s.CanUndoSample("stale") && !s.UndoSample("stale") &&
              s.UndoSample("remove") && !s.UndoSample("remove") && s.Rules.Count==0 &&
              s.Total("edited",1)==0 && s.Total("candidate",1)==0 && s.Metric(App,"signal")==1 &&
              s.Metric(App,"seenEdit")==0 && s.Metric(App,"newWord")==0 &&
              s.Learn(App,heard,heard,intended,true,"remove")=="duplicate" &&
              !ReadState(file).Contains("威信"),"undo candidate and precise counters once");
        s.Learn(App,heard,heard,intended,true,"vote1");
        s.Track(App,day,"seenEdit","newWord");
        s.Learn(App,heard,heard,intended,true,"vote2");
        s.Track(App,day,"seenEdit","evidence");
        s.Learn(App,"请查看威信。","请查看威信。","请查看微信。",true,"vote3");
        s.Track(App,day,"seenEdit","evidence","readyNow");
        var word=s.Rules.Single();
        Check(s.Ready(word) && s.Contexts(word)==2 && s.UndoSample("vote3") &&
              word.Count==2 && s.Contexts(word)==1 && !s.Ready(word) &&
              s.Metric(App,"evidence")==1 && s.Metric(App,"readyNow")==0 &&
              s.Metric(App,"seenEdit")==2 && s.Total("edited",1)==2,"undo threshold and new context");
        s.Learn(App,"我要发威信。","我要发威信。","我要发微信。",true,"vote4");
        word.Approved=true;
        Check(!s.CanUndoSample("vote4") && s.Apply(App,unrelated)==unrelated &&
              s.Hints(App,heard).Single()==word && !s.Hints(App,"密码"+heard).Any() &&
              !s.Hints(App,"无关词条").Any() && !s.Hints(all).Any() && !s.Words(App).Any(),
              "homophones are candidates only");
        word.Global=true;
        s.Save();
        s=new Learning(dir);
        word=s.Rules.Single();
        Check(s.Hints(Other,heard).Single()==word && s.Hints(all,heard).Single()==word &&
              s.Apply(all,unrelated)==unrelated && !s.Words(all).Any() &&
              s.RunCases().Single().Value && !s.Allows(all),"shared suggestions neither replace nor grant read access");
        word.Fixed=true;
        s.Save();
        Check(s.Apply(App,heard)==intended && !s.Hints(App,heard).Any() &&
              s.Words(App).Single()=="微信","fixed promotion requires explicit action");
        Check(s.Penalize(new[]{word,word},"bad1")==1 && s.Penalize(new[]{word},"bad1")==0 &&
              !word.Fixed && !word.Paused && word.Mistakes==1 && s.Apply(App,unrelated)==unrelated &&
              s.Hints(App,heard).Length==1 && !s.Words(App).Any() &&
              s.Learn(App,intended,intended,heard,true,"bad1")=="penalized" && s.Rules.Count==1,
              "single penalty demotes fixed rule, no inverse learning");
        Check(s.UndoPenalty("bad1") && !s.UndoPenalty("bad1") && word.Fixed && word.Mistakes==0 &&
              s.Apply(App,heard)==intended,"withdraw penalty once");
        Check(s.Learn(App,intended,intended,heard,true,"bad2")=="candidate" &&
              s.Rules.Count==2 && s.Penalize(new[]{word},"bad2")==1 && s.Rules.Single()==word,
              "reversal cannot seed an inverse rule even if edit was processed first");
        s=new Learning(dir);
        word=s.Rules.Single();
        Check(word.Mistakes==1 && !word.Paused && !word.Fixed &&
              s.Penalize(new[]{word},"bad2")==0 && s.Penalize(new[]{word},"bad3")==1 &&
              word.Paused && !s.IsActive(word) && !s.Hints(App).Any() && !s.CanApply(all) &&
              !s.UndoPenalty("bad2") && s.UndoPenalty("bad3") && !word.Paused &&
              s.Penalize(new[]{word},"bad4")==1,"second independent reversal pauses shared word");
        Three(s,Pad,"刚刚收到。","刚刚收到",true);
        var punctuation=s.Rules.Single(r=>r.Kind=="style");
        punctuation.Approved=true;
        Check(s.Apply(Pad,"刚刚收到。")=="刚刚收到" && s.Penalize(new[]{punctuation},"punctuation")==1 &&
              punctuation.Paused && s.Apply(Pad,"刚刚收到。")=="刚刚收到。","local punctuation paused on reversal");
        s.Track(App,day,"issue","pasteIssue","flagged","flaggedHit");
        Check(!s.UndoFlag(Other,day,"pasteIssue",true) && !s.UndoFlag(App,day,"typingIssue",true) &&
              !s.UndoFlag(App,day,"pasteIssue",false) && s.UndoFlag(App,day,"pasteIssue",true) &&
              !s.UndoFlag(App,day,"pasteIssue",true) && s.Total("issue",1)==0 && s.Total("pasteIssue",1)==0 &&
              s.Metric(App,"flagged")==0 && s.Metric(null,"flaggedHit")==0,"flag scoped and reversible once");
        s.Track(null,day,"issue","flagged");
        Check(s.UndoFlag(null,day,null,false) && s.Total("issue",1)==0,"flag for unobserved take");
        s=new Learning(dir);
        Check(!s.Failed && s.Rules.All(r=>r.Paused && !s.IsActive(r)) &&
              !s.Hints(App).Any() && !s.RunCases().Any(),"paused state survives restart");
        s.Apps.Remove(App);s.Save();
        Check(!s.Rules.Any(r=>r.App==App) && !ReadState(file).Contains("Sample") &&
              !ReadState(file).Contains("formal") && !ReadState(file).Contains("威信"),
              "revoking an app removes its style and all its words");
        s.Enabled=false;
        Check(s.StyleFor(Pad)=="default" && !s.SetStyle(Pad,"formal"),"disabled preference inert");
        s.Clear();
    }

    static void CheckP9Migration(string dir,string file)
    {
        int today=(int)(DateTime.Today.Ticks/TimeSpan.TicksPerDay);
        var sample=new {
            Version=1, Enabled=true, Apps=new[]{App}, NeverAsk=true,
            Rules=new[] {
                new {App=App,Kind="word",Before="飞叔",After="飞书",Count=8,Approved=true},
                new {App=App,Kind="word",Before="gitlab",After="GitLab",Count=5,Approved=false}
            },
            Days=new[]{new {Date=today, Totals=new {dictation=17}}}
        };
        Directory.CreateDirectory(dir);
        string legacy=new JavaScriptSerializer().Serialize(sample);
        File.WriteAllBytes(file,ProtectedData.Protect(Encoding.UTF8.GetBytes(legacy),null,DataProtectionScope.CurrentUser));
        var s=new Learning(dir);
        var word=s.Rules.Single(r=>r.After=="飞书");
        Check(!s.Failed && s.NeverAsk && s.Allows(App) && s.Apply(App,"打开飞叔")=="打开飞叔" &&
              !word.Fixed && s.Hints(App,"打开飞叔").Single()==word &&
              s.Ready(word) && s.Contexts(word)==0 && !s.Ready(s.Rules.Single(r=>r.After=="GitLab")) &&
              !s.CanApply("@global") && s.Total("dictation",1)==17,"legacy map only, no invented evidence");
        word.Global=true;
        word.Approved=false;
        s.Save(); s=new Learning(dir);
        word=s.Rules.Single(r=>r.After=="飞书");
        Check(s.Ready(word) && !word.Global && !word.Approved,"legacy local reactivation permitted");
        word.Approved=word.Global=true;
        string extra=Learning.ExtraKeys.FirstOrDefault();
        s.Count("dictation",extra);
        s=new Learning(dir);
        Check(s.Apply(App,"飞叔")=="飞叔" && s.Hints(App,"飞叔").Length==1 && !s.CanApply("@global") && s.Total("dictation",1)==18 &&
              (extra==null || s.Total(extra,1)==1),"legacy local restored, no implicit scope upgrade");
        int a=ReadState(file).IndexOf("\"Totals\":",StringComparison.Ordinal);
        if (extra!=null && a>=0) {
            string record=ReadState(file);
            Check(!record.Substring(a,record.IndexOf('}',a)-a).Contains("\""+extra+"\""),
                "new counters kept outside P9 day totals");
        }
        s.Clear();
    }

    internal static void Run(string tempDir)
    {
        string dir = Path.Combine(tempDir,"learning-check-"+Guid.NewGuid().ToString("N"));
        string file = Path.Combine(dir,"learning.dpapi");
        var s = new Learning(dir);
        try {
            Check(!s.Enabled && !s.Allows(Pad) && !s.Failed,"off by default");
            s.Count("dictation");
            s.Learn(Pad,Before,Before,After,false);
            Check(!Directory.Exists(dir) && s.Total("dictation",1)==0 && !s.Rules.Any(),"off is inert");
            CheckP11(dir,file);
            CheckP10(dir,file);
            CheckP9Migration(dir,file);
            s.Enabled = true;
            s.Apps.Add(App);
            s.NeverAsk = true;
            s.NextAskUtc = DateTime.UtcNow.AddDays(3).Ticks;
            s.Save();
            Check(!s.Failed && s.Allows(Pad) && s.Allows(App.ToUpperInvariant()) &&
                !s.Allows(Other) && !s.Allows("Writer.exe") && !s.Allows(null),"explicit authorization");
            s.Learn(Other,Before,Before,After,false);
            s.Count("issue");
            s.Count("copied-text");
            s.Count(null);
            s.Count("dictation",null,"copied-text","ai");
            Check(s.Total("issue",7)==1 && s.Total("copied-text",30)==0 &&
                s.Total("dictation",7)==1 && s.Total("ai",1)==1 &&
                s.Total("edited",1)==0,"fixed counters only");
            s.Learn(App,Before,Before,After,false);
            s.Learn(App.ToLowerInvariant(),Before,Before,After,false);
            MemoryRule phrase = s.Rules.Single();
            Check(phrase.Before=="Few Keys" && phrase.After=="FewerKeys" && phrase.Count==2,"token extraction");
            phrase.Approved = true;
            Check(!s.IsActive(phrase) && !s.Words(App).Any() && !s.RunCases().Any(),"threshold");
            phrase.Approved = false;
            s.Learn(App,"另个"+Before,"另个"+Before,"另个"+After,false);
            Check(s.Ready(phrase) && s.Contexts(phrase)==2 && phrase.Count==3 && !s.Words(App).Any() && s.Apply(App,Before)==Before &&
                s.Total("candidate",1)==1 && s.Total("edited",1)==3,"confirmation gate");
            phrase.Approved = phrase.Fixed = true;
            s.Save();
            Check(s.Apply(App,Before)==After && s.Apply(Other,Before)==Before && s.Apply(Pad,Before)==Before &&
                s.Words(App).Single()=="FewerKeys" && s.Apply(App,"XFew Keys Few KeysY")=="XFew Keys Few KeysY",
                "scoped replacement and word boundaries");
            string stored = ReadState(file);
            Check(!Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains("FewerKeys") &&
                stored.Contains("FewerKeys") && !stored.Contains("今天发给你") && !stored.Contains("项目叫") &&
                !stored.Contains("copied-text") && Directory.GetFiles(dir).Length==1,"encrypted minimal record");
            s = new Learning(dir);
            Check(!s.Failed && s.Enabled && s.NeverAsk && s.NextAskUtc>0 && s.Apply(App,Before)==After &&
                s.Total("issue",30)==1 && s.RunCases().Single().Value,"reopen");
            s.Learn(Pad,"这句测试。","这句测试。","这句测试",false);
            Check(s.Rules.Count==1,"no plain-mode style");
            for (int i=0; i<3; i++) s.Learn(Pad,"这句测试","这句测试。","这句测试",true);
            Three(s,Pad,"请打开飞叔应用","请打开飞书应用",false);
            Three(s,Pad,"请打开 codex 文档","请打开 Codex 文档",false);
            Three(s,Pad,"您好，收到","您好,收到",true);
            Check(s.Rules.Count==5 && s.Rules.Any(r => r.Before=="飞叔" && r.After=="飞书") &&
                s.Total("reverted",1)==3 && !s.Words(Pad).Any(),"Han, case and style candidates");
            foreach (var rule in s.Rules) {rule.Approved=true;rule.Fixed=rule.Kind=="word";}
            s.Save();
            Check(s.Apply(Pad,"飞叔，codex。 ")=="飞书,Codex " && s.Apply(Pad,"还好吗？")=="还好吗？" &&
                s.Apply(Pad,"继续……")=="继续……" && s.Apply(Pad,"codexpro")=="codexpro" &&
                s.Words(Pad).Count()==2 && s.RunCases().Count==5 && s.RunCases().Values.All(v=>v),
                "live regression across combined rules");
            int n = s.Rules.Count;
            foreach (string prefix in new[] { "密码", "验证码", "金额", "三万元", "2026年", "八月", "a@b", "https://", "api key", "123" }) {
                string raw = prefix+" 请改 gitlab";
                s.Learn(Pad,raw,raw,raw.Replace("gitlab","GitLab"),true);
                Check(s.Apply(Pad,prefix+" codex。")==prefix+" codex。","sensitive input");
            }
            s.Learn(Pad,"请安排明天出发","请安排明天出发","请安排今天出发",true);
            s.Learn(Pad,"请安排发货","请安排发货","请不要发货",true);
            s.Learn(Pad,"请发给张三","请发给张三","还是留到开会后再说吧",true);
            s.Learn(Pad,"请看此文","请看 gitlab 文档","请看 GitLab 文档",true);
            s.Learn(Pad,"gitlab","gitlab","GitLab",true);
            Check(s.Rules.Count==n,"no sensitive, rewritten, paraphrased or stand-alone phrase");
            Three(s,Pad,"请打开 codex 文档","请打开 CODEX 文档",true);
            var conflicting = s.Rules.Single(r => r.After=="CODEX");
            conflicting.Approved = true;
            Check(!s.IsActive(conflicting) && s.Apply(Pad,"codex")=="codex" &&
                s.RunCases().Values.Count(v=>!v)==2,"conflicting approvals visibly fail");
            s.Rules.Remove(conflicting);
            s.Apps.Clear();
            s.Save();
            Check(!s.Rules.Any(r=>r.App==App) && !s.Allows(App) && !ReadState(file).Contains("FewerKeys") &&
                s.RunCases().Values.All(v=>v),"revocation and rule deletion");
            s.Enabled = false;
            s.Save();
            Check(!s.Words(Pad).Any() && !s.RunCases().Any() && s.Apply(Pad,"codex。")=="codex。" &&
                !new Learning(dir).Enabled,"paused across restart");
            s.Clear();
            Check(!s.Failed && !s.Enabled && !s.NeverAsk && s.NextAskUtc==0 && !File.Exists(file) &&
                !s.Rules.Any() && s.Total("edited",30)==0,"clear everything");
            int date = (int)(DateTime.Today.Ticks/TimeSpan.TicksPerDay);
            var counts = new { Version=1, Enabled=true, Apps=new string[0], Rules=new MemoryRule[0],
                Days=new[] { 0,6,7,29,30,-1 }.Select(i=>new { Date=date-i, Totals=new { dictation=1 } }).ToArray() };
            string sample = new JavaScriptSerializer().Serialize(counts);
            File.WriteAllBytes(file,ProtectedData.Protect(Encoding.UTF8.GetBytes(sample),null,DataProtectionScope.CurrentUser));
            s = new Learning(dir);
            Check(s.Total("dictation",1)==1 && s.Total("dictation",7)==2 && s.Total("dictation",30)==4 &&
                !ReadState(file).Contains((date-30).ToString()),"rolling local calendar days");
            File.WriteAllBytes(file,new byte[] { 1,2,3 });
            s = new Learning(dir);
            s.Enabled = true;
            s.Save();
            Check(s.Failed && !s.Allows(Pad) && new FileInfo(file).Length==3,"corruption fails closed");
        } finally {
            s.Clear();
            if (Directory.Exists(dir)) Directory.Delete(dir);
        }
    }
}
