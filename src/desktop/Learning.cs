using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

internal sealed class MemoryRule
{
    public string App { get; set; }
    public string Kind { get; set; }
    public string Before { get; set; }
    public string After { get; set; }
    public int Count { get; set; }
    public bool Approved { get; set; }
    public bool Global { get; set; }
    public bool Fixed { get; set; }
    public bool Paused { get; set; }
    public int Mistakes { get; set; }

    // P10 interprets any approved word as an unconditional replacement.
    // Its view of a P11 suggestion or paused rule must therefore be disabled.
    internal MemoryRule OnDisk()
    {
        var copy=(MemoryRule)MemberwiseClone();
        if (Paused || (Kind=="word" && !Fixed)) copy.Approved=copy.Global=false;
        return copy;
    }

    // These never enter the plain-text dictionary export.
    internal readonly List<string> Samples = new List<string>();
    internal bool LegacyApproval;
}

// Owned by the desktop dispatcher. No utterance, document, keystroke or audio history.
internal sealed partial class Learning
{
    sealed class Day
    {
        public int Date { get; set; }
        public Dictionary<string,int> Totals { get; set; }
        public Dictionary<string,int> Extra { get; set; }
        public Dictionary<string,Dictionary<string,int>> ByApp { get; set; }
    }
    sealed class State
    {
        public int Version { get; set; }
        public bool Enabled { get; set; }
        public bool NeverAsk { get; set; }
        public long NextAskUtc { get; set; }
        public List<string> Apps { get; set; }
        public List<MemoryRule> Rules { get; set; }
        public List<Day> Days { get; set; }
        public string LocalKey { get; set; }
        public string[][] Contexts { get; set; }
        public bool[] LocalApprovals { get; set; }
        public List<string> RecentTakes { get; set; }
        public bool[] Reviewed { get; set; }
        public bool[] Shared { get; set; }
        public Dictionary<string,string> Styles { get; set; }
    }

    const int MaxRules = 64, Threshold = 3, MaxRecent = 256;
    byte[] localKey;
    readonly List<string> recentTakes = new List<string>();
    static readonly string[] Keys = { "dictation", "ai", "failure", "undo", "retry", "copy",
        "fallback", "unverified", "edited", "reverted", "candidate", "issue",
        "pasteIssue", "typingIssue", "focusFailure", "clipboardFailure", "dispatchFailure" };
    static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    readonly string file;
    readonly List<Day> days = new List<Day>();
    readonly Dictionary<string,string> styles = new Dictionary<string,string>(Paths);
    public readonly List<string> Apps = new List<string>();
    public readonly List<MemoryRule> Rules = new List<MemoryRule>();
    public bool Enabled, NeverAsk;
    public long NextAskUtc;
    public bool Failed { get; private set; }

    public Learning(string root)
    {
        file = Path.Combine(root, "learning.dpapi");
        try {
            if (File.Exists(file+".new")) File.Delete(file+".new");
            if (!File.Exists(file)) return;
            if (new FileInfo(file).Length > 1024*1024) throw new InvalidDataException();
            byte[] bytes = ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser);
            State data;
            try { data = Json.Deserialize<State>(Encoding.UTF8.GetString(bytes)); }
            finally { Array.Clear(bytes,0,bytes.Length); }
            if (data == null || data.Version != 1 || data.Apps == null ||
                data.Rules == null || data.Days == null) throw new InvalidDataException();
            Apps.AddRange(data.Apps);
            Rules.AddRange(data.Rules);
            days.AddRange(data.Days);
            // P9 rejects days containing unknown counter keys. Keep the P10
            // additions in separate properties on disk and merge on load.
            foreach (Day day in days) {
                if (day == null || day.Extra == null || day.Totals == null) continue;
                foreach (var pair in day.Extra)
                    if (ExtraKeys.Contains(pair.Key) && pair.Value > 0) day.Totals[pair.Key] = pair.Value;
                day.Extra = null;
            }
            LoadEvidence(data);
            // P9/P10 have no explicit fixed flag. Their confirmed words migrate
            // to suggestions with the same scope, never to forced replacement.
            if(data.Reviewed!=null || data.Shared!=null) {
                if(data.Reviewed==null || data.Shared==null || data.Reviewed.Length!=Rules.Count ||
                   data.Shared.Length!=Rules.Count)throw new InvalidDataException();
                for(int i=0;i<Rules.Count;i++){
                    if(Rules[i]==null)continue;
                    Rules[i].Approved=data.Reviewed[i];
                    Rules[i].Global=data.Shared[i];
                }
            } else foreach(var rule in Rules) if(rule!=null)rule.Fixed=false;
            if(data.Styles!=null)foreach(var pair in data.Styles)
                if(Authorized(pair.Key) && KnownStyle(pair.Value))styles[pair.Key]=pair.Value;
            Enabled = data.Enabled;
            NeverAsk = data.NeverAsk;
            NextAskUtc = data.NextAskUtc;
            // Protect old executable rollbacks as soon as an existing
            // approved word migrates. The replacement is atomic.
            if (Prune() || (data.Reviewed==null && Rules.Any(r=>r.Approved && r.Kind=="word"))) Save();
        } catch {
            // Preserve a damaged or unreadable file until the user explicitly clears it.
            Reset();
            Failed = true;
        }
    }

    static bool Digest(string hash)
    {
        return hash != null && hash.Length == 24 && Convert.FromBase64String(hash).Length == 16;
    }

    void LoadEvidence(State data)
    {
        if (data.Contexts == null && data.LocalApprovals == null) {
            // A P9 rule already approved for one application stays available
            // there. Unknown historical contexts are never manufactured.
            foreach (var r in Rules) if (r != null) {
                r.LegacyApproval = r.Approved && r.Count >= Threshold;
                r.Global = false;
            }
            return;
        }
        if (data.Contexts == null || data.Contexts.Length != Rules.Count ||
            data.LocalApprovals == null || data.LocalApprovals.Length != Rules.Count ||
            data.RecentTakes == null || data.RecentTakes.Count > MaxRecent) throw new InvalidDataException();
        if (data.LocalKey != null) {
            localKey = Convert.FromBase64String(data.LocalKey);
            if (localKey.Length != 32) throw new InvalidDataException();
        }
        for (int i=0; i<Rules.Count; i++) {
            var r = Rules[i];
            if (r == null) continue;
            var samples = data.Contexts[i];
            if (samples == null || samples.Length > 2 || samples.Any(s=>!Digest(s)) ||
                samples.Length > 0 && localKey == null) throw new InvalidDataException();
            r.Samples.AddRange(samples.Distinct());
            r.LegacyApproval = data.LocalApprovals[i];
        }
        if (data.RecentTakes.Count > 0 && localKey == null || data.RecentTakes.Any(s=>!Digest(s)))
            throw new InvalidDataException();
        recentTakes.AddRange(data.RecentTakes);
    }

    // A local, per-store HMAC key and the bounded comparison tags live only
    // inside the current user's encrypted file. No original contexts or tickets.
    string Tag(string purpose,string input)
    {
        if (localKey == null) {
            localKey = new byte[32];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(localKey);
        }
        byte[] payload = Encoding.UTF8.GetBytes(purpose+"\0"+input);
        try {
            using (var hmac = new HMACSHA256(localKey))
                return Convert.ToBase64String(hmac.ComputeHash(payload),0,16);
        } finally { Array.Clear(payload,0,payload.Length); }
    }
    static bool LocalExe(string path)
    {
        if (String.IsNullOrEmpty(path) || path.Length > 1024 ||
            !Regex.IsMatch(path, @"^[a-zA-Z]:\\") || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            path.IndexOf(':',2) >= 0) return false;
        try { return Paths.Equals(path,Path.GetFullPath(path)); }
        catch (Exception) { return false; }
    }
    bool Authorized(string app)
    {
        return app == "@pad" || (LocalExe(app) && Apps.Contains(app, Paths));
    }
    public bool Allows(string app) { return Enabled && !Failed && Authorized(app); }
    // The sentinel can receive approved words, never authorize read access.
    public bool CanApply(string app)
    {
        return Allows(app) || (Enabled && !Failed && app == "@global" && Confirmed().Any(IsGlobal));
    }
    static bool KnownStyle(string id)
    {
        return id=="concise" || id=="faithful" || id=="formal";
    }

    public string StyleFor(string app)
    {
        string style;
        return Allows(app) && styles.TryGetValue(app,out style) ? style : "default";
    }

    public bool SetStyle(string app,string style)
    {
        if(!Allows(app) || (!KnownStyle(style) && style!="default"))return false;
        if(style=="default")styles.Remove(app);else styles[app]=style;
        Save();
        return !Failed;
    }

    static bool KnownKey(string key)
    {
        return key != null && (Keys.Contains(key) || ExtraKeys.Contains(key));
    }

    static int Today { get { return (int)(DateTime.Today.Ticks / TimeSpan.TicksPerDay); } }
    bool Prune()
    {
        int today = Today;
        int removed = days.RemoveAll(d => d == null || d.Date > today || d.Date <= today-30 ||
            d.Totals == null);
        foreach (Day d in days) foreach (var key in d.Totals.Where(p => !KnownKey(p.Key) || p.Value < 0)
            .Select(p => p.Key).ToArray()) {
            d.Totals.Remove(key);
            removed++;
        }
        removed += Apps.RemoveAll(a => !LocalExe(a));
        removed += Rules.RemoveAll(r => r == null || !Authorized(r.App) || !Valid(r));
        foreach(var path in styles.Keys.Where(k=>!Authorized(k)).ToArray()){
            styles.Remove(path);
            removed++;
        }
        PruneBreakdown();
        PruneReceipts();
        foreach(var r in Rules){
            if(r.Mistakes<0)r.Mistakes=0;
            if(r.Mistakes>=2 || (r.Mistakes>0 && r.Kind=="style"))r.Paused=true;
            if(r.Fixed && !IsFixed(r)){r.Fixed=false;removed++;}
        }
        if (Rules.Count > MaxRules) throw new InvalidDataException();
        foreach (var r in Rules) if (r.Global && (!r.Approved || !IsGlobal(r))) {
            r.Global = false;
            removed++;
        }
        return removed != 0;
    }
    public void Save()
    {
        if (Failed) return;
        string temp = file+".new";
        try {
            Prune();
            var data = new State { Version=1, Enabled=Enabled, NeverAsk=NeverAsk, NextAskUtc=NextAskUtc,
                Apps=Apps, Styles=styles, Rules=Rules.Select(r=>r.OnDisk()).ToList(),
                Reviewed=Rules.Select(r=>r.Approved).ToArray(), Shared=Rules.Select(r=>r.Global).ToArray(),
                Days=days.Select(d => new Day {
                    Date=d.Date, ByApp=d.ByApp,
                    Totals=d.Totals.Where(p => Keys.Contains(p.Key)).ToDictionary(p => p.Key,p => p.Value),
                    Extra=d.Totals.Where(p => !Keys.Contains(p.Key) && KnownKey(p.Key)).ToDictionary(p => p.Key,p => p.Value)
                }).ToList(),
                LocalKey=localKey == null ? null : Convert.ToBase64String(localKey),
                Contexts=Rules.Select(r=>r.Samples.ToArray()).ToArray(),
                LocalApprovals=Rules.Select(r=>r.LegacyApproval).ToArray(), RecentTakes=recentTakes };
            byte[] bytes = Encoding.UTF8.GetBytes(Json.Serialize(data));
            byte[] encrypted;
            try { encrypted = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser); }
            finally { Array.Clear(bytes,0,bytes.Length); }
            // Never replace a readable P9/P10 state with a file larger than
            // the on-load bound. Surface the error while the prior state is intact.
            if (encrypted.Length > 1024*1024) throw new InvalidDataException();
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            using (var stream = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                stream.Write(encrypted,0,encrypted.Length);
                stream.Flush(true);
            }
            if (File.Exists(file)) File.Replace(temp,file,null);
            else File.Move(temp,file);
        } catch {
            Failed = true;
            Enabled = false;
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }
    void Reset()
    {
        Enabled = NeverAsk = false;
        NextAskUtc = 0;
        Apps.Clear();
        Rules.Clear();
        days.Clear();
        styles.Clear();
        ForgetReceipts();
        recentTakes.Clear();
        if (localKey != null) Array.Clear(localKey,0,localKey.Length);
        localKey = null;
    }
    public void Clear()
    {
        Reset();
        Failed = false;
        foreach (string path in new[] { file+".new",file }) {
            try { File.Delete(path); }
            catch (DirectoryNotFoundException) { }
            catch { Failed = true; }
        }
    }

    Day CurrentDay()
    {
        int today = Today;
        Day day = days.Find(d => d.Date == today);
        if (day == null) {
            day = new Day { Date=today, Totals=new Dictionary<string,int>() };
            days.Add(day);
        }
        return day;
    }
    void Mark(string key)
    {
        Day day = CurrentDay();
        int n;
        day.Totals.TryGetValue(key,out n);
        if (n < Int32.MaxValue) day.Totals[key] = n+1;
    }
    public void Count(params string[] keys)
    {
        if (!Enabled || Failed || keys == null) return;
        bool changed = false;
        foreach (var key in keys) {
            if (!KnownKey(key)) continue;
            Mark(key);
            changed = true;
        }
        if (changed) Save();
    }
    public int Total(string key,int span)
    {
        if (!KnownKey(key) || span < 1 || span > 30) return 0;
        int today = Today;
        return (int)Math.Min(Int32.MaxValue, days.Where(d => d.Date <= today && d.Date > today-span &&
            d.Totals.ContainsKey(key)).Sum(d => (long)d.Totals[key]));
    }

    // Reject the whole observation around credentials, identifiers, amounts and dates.
    // Deictic words may occur in unchanged context, never inside a learned substitution.
    static readonly Regex Sensitive = new Regex(
        @"[\p{N}\p{Sc}\p{C}@＠#%％/\\_=<>]|[A-Za-z]\.[A-Za-z]|[A-Za-z]{25,}|" +
        @"密码|口令|密钥|令牌|验证码|身份证|护照|银行卡|账号|卡号|地址|电话|邮箱|病历|金额|转账|支付|收款|付款|余额|美元|日元|人民币|元钱|パスワード|" +
        @"[零〇一二三四五六七八九十百千万亿两壹贰叁肆伍陆柒捌玖拾佰仟]{2,}|[零〇一二三四五六七八九十两][元块角万亿年月日号点时分秒周天]|星期|周[一二三四五六日天]|" +
        @"(?<![A-Za-z])(?:password|passcode|secret|token|api[ -]?key|pin|otp|account|credit|bank|email|address|phone|ssn|usd|jpy|cny|dollars?|yen)(?![A-Za-z])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex ProtectedTerm = new Regex(
        @"[零〇一二三四五六七八九十百千万亿两壹贰叁肆伍陆柒捌玖拾佰仟年月日时分秒周钱元块不没无非否勿别未莫禁止]|今天|明天|昨天|上午|下午|晚上|取消|确认|同意|拒绝|删除|保留|撤销|改成|改为|还是|算了|不要|ない|ません|" +
        @"(?<![A-Za-z])(?:no|not|never|now|yes|cancel|accept|decline|deny|delete|remove|keep|can|cannot|will|won|don|isn|aren|should|would|could|must|on|off|" +
        @"today|tomorrow|yesterday|morning|afternoon|evening|monday|tuesday|wednesday|thursday|friday|saturday|sunday|" +
        @"january|february|march|april|may|june|july|august|september|october|november|december|zero|one|two|three|four|five|six|seven|eight|nine|ten|hundred|thousand|million)(?![A-Za-z])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static bool Safe(string value)
    {
        return !String.IsNullOrWhiteSpace(value) && value.Length <= 1024 && !Sensitive.IsMatch(value);
    }
    static bool Latin(char ch) { return ch >= 'a' && ch <= 'z' || ch >= 'A' && ch <= 'Z'; }
    static bool Han(char ch) { return ch >= '\u4e00' && ch <= '\u9fff'; }
    static bool Token(string s)
    {
        return s.Length >= 2 && s.Length <= 24 && !ProtectedTerm.IsMatch(s) &&
            (s.Length <= 6 && s.All(Han) || Regex.IsMatch(s, @"^[a-zA-Z]+(?: [a-zA-Z]+){0,2}$"));
    }
    static bool Similar(string before,string after)
    {
        if (Han(before[0]) || Han(after[0])) {
            if (before.Length != after.Length || !Han(before[0]) || !Han(after[0])) return false;
            // Windows zh-CN sorts Han characters by pronunciation. Proximity is only
            // a conservative typo filter, never proof of equivalence or user consent.
            var collator = CultureInfo.GetCultureInfo("zh-CN").CompareInfo;
            int changes = 0;
            for (int i=0; i<before.Length; i++) {
                if (before[i] == after[i]) continue;
                var a = collator.GetSortKey(before[i].ToString()).KeyData;
                var b = collator.GetSortKey(after[i].ToString()).KeyData;
                if (++changes > 2 || a.Length < 2 || b.Length < 2 ||
                    Math.Abs(256*(a[0]-b[0]) + a[1]-b[1]) > 64) return false;
            }
            return true;
        }
        // Allow casing, spacing and small spelling changes, including Few Keys → FewerKeys.
        string x = before.Replace(" ","").ToUpperInvariant(), y = after.Replace(" ","").ToUpperInvariant();
        if (x == y) return true;
        if (Math.Min(x.Length,y.Length) < 3 || before.Contains(" ") && after.Contains(" ")) return false;
        int[] dist = Enumerable.Range(0,y.Length+1).ToArray();
        for (int i=0; i<x.Length; i++) {
            int diagonal = dist[0]++;
            for (int j=0; j<y.Length; j++) {
                int prev = dist[j+1];
                dist[j+1] = Math.Min(diagonal+(x[i] == y[j] ? 0 : 1), Math.Min(prev,dist[j])+1);
                diagonal = prev;
            }
        }
        return dist[y.Length] <= Math.Min(3, (Math.Max(x.Length,y.Length)+1)/3);
    }

    static bool Style(string before,string after)
    {
        if (before == after) return false;
        if (before == "" || after == "") return before+after == "。" || before+after == ".";
        return before.Length == 1 && after.Length == 1 &&
            new[] { "，,", "。.", "！!", "？?" }.Any(pair => pair.Contains(before) && pair.Contains(after));
    }
    static bool Valid(MemoryRule r)
    {
        if (r.Count < 1 || r.Before == null || r.After == null || r.Before == r.After) return false;
        if (r.Kind == "style") return Style(r.Before,r.After);
        return r.Kind == "word" && Safe(r.Before) && Safe(r.After) && Token(r.Before) &&
            Token(r.After) && Similar(r.Before,r.After);
    }
    static string WithoutStyle(string s) { return Regex.Replace(s,@"[ ，,。.!！?？]",""); }
    static bool Anchor(char c)
    {
        return Han(c) && "的了是和与我你他她请将想用把给从在到叫开点去看写说发让向为改有要再着".IndexOf(c) < 0;
    }
    static MemoryRule Extract(string app,string raw,string a,string b,bool smart)
    {
        int left = 0, right = 0, common = Math.Min(a.Length,b.Length);
        while (left < common && a[left] == b[left]) left++;
        while (right < common-left && a[a.Length-1-right] == b[b.Length-1-right]) right++;
        var rule = new MemoryRule { App=app, Count=1, Kind="style",
            Before=a.Substring(left,a.Length-left-right), After=b.Substring(left,b.Length-left-right) };
        if (smart && Style(rule.Before,rule.After) && Format(a,rule) == b) return rule;
        while (left > 0 && Latin(a[left-1])) left--;
        while (right > 0 && Latin(a[a.Length-right])) right--;
        if (a.Length-left-right == 1 && b.Length-left-right == 1 && Han(a[left]) && Han(b[left])) {
            if (left > 0 && Anchor(a[left-1])) left--;
            else if (right > 0 && Anchor(a[a.Length-right])) right--;
            else return null;
        }
        rule.Kind = "word";
        rule.Before = a.Substring(left,a.Length-left-right);
        rule.After = b.Substring(left,b.Length-left-right);
        // Require actual surrounding prose. A stand-alone phrase cannot become its own history.
        if (!Valid(rule) || (a.Substring(0,left)+a.Substring(a.Length-right)).Count(Char.IsLetter) < 2 ||
            !OriginalContains(raw,a,rule,left)) return null;
        return rule;
    }

    // Partial changes outside a proposed term are normal after AI cleanup.
    // Accept them only if the ASR also contains this term with the same two
    // neighbouring letters, so a hallucinated AI spelling cannot train ASR.
    static bool OriginalContains(string raw,string printed,MemoryRule rule,int left)
    {
        if (!HasWord(raw,rule.Before)) return false;
        string speech = WithoutStyle(raw);
        if (speech == WithoutStyle(printed)) return true;
        string head=WithoutStyle(printed.Substring(0,left));
        string tail=WithoutStyle(printed.Substring(left+rule.Before.Length));
        string term=WithoutStyle(rule.Before);
        // Match a contiguous pair of neighbouring letters on either side,
        // or one on each side. Preserve the original word boundary test.
        for (int l=0; l<=2; l++) {
            int r=2-l;
            if (head.Length<l || tail.Length<r) continue;
            string p=head.Substring(head.Length-l), q=tail.Substring(0,r);
            if ((p+q).All(Char.IsLetter) && speech.Contains(p+term+q)) return true;
        }
        return false;
    }

    public int Contexts(MemoryRule rule)
    {
        return rule != null && rule.Kind == "word" ? rule.Samples.Count : 0;
    }
    public bool Ready(MemoryRule rule)
    {
        return rule != null && rule.Count >= Threshold && Valid(rule) &&
            (rule.Kind == "style" || rule.LegacyApproval || Contexts(rule) >= 2);
    }
    bool IsGlobal(MemoryRule rule)
    {
        return rule.Global && rule.Kind == "word" && rule.Count >= Threshold && Contexts(rule) >= 2;
    }

    // Context diversity is capped at two witnesses. Whitespace, punctuation
    // and casing changes cannot turn one repeated sentence into two contexts.
    void RememberContext(MemoryRule rule,string original)
    {
        if (rule.Kind != "word" || rule.Samples.Count >= 2) return;
        string context = Regex.Replace(original.Normalize(NormalizationForm.FormKC),
            @"[^\p{L}\p{M}]",String.Empty).ToUpperInvariant();
        string token = Tag("context",context);
        if (!rule.Samples.Contains(token)) rule.Samples.Add(token);
    }

    void RememberTake(string id)
    {
        if(recentTakes.Count>=MaxRecent)recentTakes.RemoveAt(0);
        recentTakes.Add(id);
    }

    public string Learn(string app,string original,string printed,string final,bool smart,string take=null)
    {
        if (!Allows(app)) return "blocked";
        if (String.IsNullOrWhiteSpace(printed) || String.IsNullOrWhiteSpace(final) ||
            printed == final) return "rejected";
        string id=null;
        if (take != null) {
            if (String.IsNullOrWhiteSpace(take) || take.Length > 128) return "blocked";
            id = Tag("take",take);
            if (lastPenalty!=null && lastPenalty.Id==id) return "penalized";
            if (recentTakes.Contains(id)) return "duplicate";
            RememberTake(id);
        }
        lastSample=null;
        Mark("edited");
        bool reverted=smart && original==final;
        if (reverted) Mark("reverted");
        string result = "blocked";
        if (Safe(original) && Safe(printed) && Safe(final)) {
            result = "rejected";
            MemoryRule item = Extract(app,original.Trim(),printed.Trim(),final.Trim(),smart);
            if (item != null) {
                var old = Rules.Find(r => Paths.Equals(r.App,app) && r.Kind == item.Kind &&
                    r.Before == item.Before && r.After == item.After);
                if (old != null) {
                    if(id!=null)lastSample=new SampleReceipt(id,old,old.Count,reverted);
                    if (old.Count < Int32.MaxValue) old.Count++;
                    RememberContext(old,printed);
                    result = "evidence";
                } else {
                    MemoryRule stale=null;
                    if (Rules.Count >= MaxRules) {
                        stale = Rules.FirstOrDefault(r => !r.Approved && r.Count == 1);
                        if (stale != null) Rules.Remove(stale);
                    }
                    if (Rules.Count < MaxRules) {
                        if(id!=null)lastSample=new SampleReceipt(id,item,0,reverted){Evicted=stale};
                        RememberContext(item,printed);
                        Rules.Add(item);
                        Mark("candidate");
                        result = "candidate";
                    } else result = "full";
                }
            }
        }
        Save();
        return Failed ? "blocked" : result;
    }

    static bool Matches(string text,int index,string word)
    {
        int end = index+word.Length;
        return end <= text.Length && String.CompareOrdinal(text,index,word,0,word.Length) == 0 &&
            (!Latin(word[0]) || ((index == 0 || !Latin(text[index-1])) && (end == text.Length || !Latin(text[end]))));
    }
    static bool HasWord(string text,string word)
    {
        for (int i=0; i<=text.Length-word.Length; i++)
            if (Matches(text,i,word)) return true;
        return false;
    }
    static bool Conflicts(MemoryRule a,MemoryRule b)
    {
        if (a == b || a.Kind != b.Kind || (a.Before == b.Before && a.After == b.After)) return false;
        if (a.Kind == "style") return a.Before == b.Before || a.Before == b.After || b.Before == a.After;
        return HasWord(a.Before,b.Before) || HasWord(b.Before,a.Before) ||
            HasWord(a.After,b.Before) || HasWord(b.After,a.Before);
    }
    IEnumerable<MemoryRule> Confirmed()
    {
        return Rules.Where(r => r.Approved && !r.Paused && Allows(r.App) && Ready(r));
    }
    MemoryRule[] Active(string app)
    {
        if (!CanApply(app)) return new MemoryRule[0];
        var rules = Confirmed().Where(r => Paths.Equals(app,r.App) || IsGlobal(r))
            .OrderByDescending(r => Paths.Equals(app,r.App)).ToArray();
        return rules.Where(r => !rules.Any(other => Conflicts(r,other))).ToArray();
    }
    public bool IsActive(MemoryRule rule)
    {
        return rule != null && Active(rule.App).Contains(rule);
    }
    bool IsFixed(MemoryRule rule)
    {
        return rule.Fixed && rule.Kind=="word" && rule.Approved && !rule.Paused &&
               rule.Mistakes==0 && Ready(rule) && Contexts(rule)>=2;
    }

    // A soft preference can inform local cleanup, never bias ASR or replace
    // an unrelated homophone in the transcript without a model decision.
    public MemoryRule[] Hints(string app,string text=null)
    {
        if(text!=null && !Safe(text))return new MemoryRule[0];
        return Active(app).Where(r=>r.Kind=="word" && !IsFixed(r) &&
                (text==null || HasWord(text,r.Before)))
            .OrderBy(r=>r.Mistakes).ThenByDescending(r=>Paths.Equals(r.App,app))
            .ThenByDescending(r=>r.Count).ToArray();
    }

    public IEnumerable<string> Words(string app)
    {
        return Active(app).Where(IsFixed).Select(r => r.After).Distinct().ToArray();
    }
    static bool Comma(MemoryRule rule) { return rule.Before == "," || rule.Before == "，"; }
    static string Format(string text,MemoryRule r)
    {
        if (Comma(r)) return text.Replace(r.Before,r.After);
        string body = text.TrimEnd();
        if (!body.EndsWith(r.Before,StringComparison.Ordinal)) return text;
        int i = body.Length-r.Before.Length;
        if (i == 0 || !Char.IsLetter(body[i-1])) return text;
        return body.Substring(0,i)+r.After+text.Substring(body.Length);
    }
    public string Apply(string app,string text)
    {
        MemoryRule[] matched;
        return Apply(app,text,out matched);
    }
    public string Apply(string app,string text,out MemoryRule[] matched)
    {
        matched = new MemoryRule[0];
        if (!CanApply(app) || !Safe(text)) return text;
        var rules = Active(app);
        if (rules.Length == 0) return text;
        var words = rules.Where(IsFixed).ToArray();
        var hits = new List<MemoryRule>();
        var result = new StringBuilder(text.Length);
        for (int i=0; i<text.Length;) {
            var hit = words.FirstOrDefault(r => Matches(text,i,r.Before));
            if (hit == null) result.Append(text[i++]);
            else {
                if (!hits.Contains(hit)) hits.Add(hit);
                result.Append(hit.After);
                i += hit.Before.Length;
            }
        }
        string formatted = result.ToString();
        foreach (var r in rules.Where(r => r.Kind == "style")) {
            string next = Format(formatted,r);
            if (next != formatted) hits.Add(r);
            formatted = next;
        }
        if (formatted != text) matched = hits.ToArray();
        return formatted;
    }
    public Dictionary<string,bool> RunCases()
    {
        var results = new Dictionary<string,bool>();
        // Include conflicting approvals: a silently skipped rule must show as a failed test.
        foreach (var r in Confirmed()) {
            string template = r.Kind == "word" ? "「{0}」" : Comma(r) ? "「甲{0}乙」" : "甲乙{0}";
            string input = String.Format(template,r.Before), expected = String.Format(template,r.After);
            string label = "#"+(results.Count+1)+"  "+Path.GetFileName(r.App)+"  "+input+" → "+expected;
            if(r.Kind=="word" && !IsFixed(r)){
                // This exercises selection and non-interference, not the AI decision.
                results[label] = Hints(r.App,input).Contains(r) && Apply(r.App,input)==input &&
                    (!IsGlobal(r) || (Hints("@global",input).Contains(r) && Apply("@global",input)==input));
                continue;
            }
            results[label] = Apply(r.App,input) == expected && Apply(r.App,expected) == expected &&
                (r.Kind != "word" || Words(r.App).Contains(r.After)) &&
                (!IsGlobal(r) || (Apply("@global",input) == expected &&
                    Apply("@global",expected) == expected && Words("@global").Contains(r.After)));
        }
        return results;
    }
}
