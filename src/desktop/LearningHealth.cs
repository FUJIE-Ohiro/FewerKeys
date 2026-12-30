using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

// Daily counts only. No session handles, tickets, window titles, drafts or timestamps.
internal sealed partial class Learning
{
    public static readonly string[] ExtraKeys={
        "p10","p10Local","p10Api","p10Failure","p10Denied","signal","eligible","attempt",
        "bound","quiet","seenEdit","lost","unsupported","unsafe","unmatched","busy","unstable",
        "newWord","evidence","blocked","duplicate","rejected","full","localResult","typedOnly",
        "checked","hinted","hit","globalHit","sentHit","verifiedHit","changedHit","reversedHit",
        "readyNow","globalOnly","noText","dismissedHit","badTarget","approval","shareApproval","disableRule","flagged","flaggedHit",
        "penalized","penaltyUndo","sampleUndo","contextUsed","contextChanged","undoCorrection","cancelLearning","continued","styleUsed","noiseUsed"
    };

    // Transient receipts support undo from the current result only. They
    // contain references and counts, never the whole phrase or raw take id.
    sealed class SampleReceipt
    {
        internal readonly string Id;
        internal readonly MemoryRule Rule;
        internal readonly int PriorCount,PriorContexts,LearnDay;
        internal readonly bool Reverted,Approved;
        internal int EventDay;
        internal string[] Marks;
        internal MemoryRule Evicted;
        internal SampleReceipt(string id,MemoryRule rule,int count,bool reverted)
        {
            Id=id;Rule=rule;PriorCount=count;PriorContexts=rule.Samples.Count;
            LearnDay=Today;Reverted=reverted;Approved=rule.Approved;
        }
    }
    sealed class FlagReceipt
    {
        internal string App,Route;
        internal int Day;
        internal bool Hit;
    }
    sealed class Change
    {
        internal MemoryRule Rule;
        internal int Mistakes;
        internal bool Fixed,Global;
    }
    sealed class PenaltyReceipt
    {
        internal string Id;
        internal Change[] Changes;
    }
    FlagReceipt lastFlag;
    SampleReceipt lastSample;
    PenaltyReceipt lastPenalty;

    void ForgetReceipts()
    {
        lastFlag=null;lastSample=null;lastPenalty=null;
    }
    void PruneReceipts()
    {
        if(!Enabled || Failed){ForgetReceipts();return;}
        if(lastFlag!=null && lastFlag.App!=null && !Authorized(lastFlag.App))lastFlag=null;
        if(lastSample!=null){
            if(!Rules.Contains(lastSample.Rule))lastSample=null;
            else if(lastSample.Evicted!=null && !Authorized(lastSample.Evicted.App))lastSample.Evicted=null;
        }
        if(lastPenalty!=null && lastPenalty.Changes.Any(c=>!Rules.Contains(c.Rule)))lastPenalty=null;
    }
    void CaptureMarks(string app,int day,string[] keys)
    {
        if(keys.Contains("issue") && keys.Contains("flagged"))
            lastFlag=new FlagReceipt{App=app,Day=day,Hit=keys.Contains("flaggedHit"),
                Route=keys.FirstOrDefault(k=>k=="pasteIssue" || k=="typingIssue")};
        var receipt=lastSample;
        if(receipt==null || receipt.Marks!=null || !Paths.Equals(app,receipt.Rule.App) ||
           !keys.Contains("seenEdit") || !keys.Contains(receipt.PriorCount==0?"newWord":"evidence"))return;
        receipt.EventDay=day;
        receipt.Marks=keys.Where(k=>k=="seenEdit" || k=="newWord" || k=="evidence" || k=="readyNow").ToArray();
    }

    static void Decrement(Dictionary<string,int> row,string key)
    {
        int count;
        if(row==null || key==null || !row.TryGetValue(key,out count))return;
        if(count<=1)row.Remove(key);else row[key]=count-1;
    }
    void Unmark(string app,int date,params string[] keys)
    {
        var day=days.Find(d=>d.Date==date);
        if(day==null)return;
        Dictionary<string,int> row=null;
        if(app!=null && day.ByApp!=null)day.ByApp.TryGetValue(app,out row);
        foreach(var key in keys){
            Decrement(day.Totals,key);
            Decrement(row,key);
        }
    }
    public bool UndoFlag(string app,int day,string route,bool hit)
    {
        var mark=lastFlag;
        if(!Enabled || Failed || mark==null || mark.Day!=day || !Paths.Equals(mark.App,app) ||
           mark.Route!=route || mark.Hit!=hit)return false;
        lastFlag=null;
        Unmark(mark.App,mark.Day,"issue",route,"flagged",hit?"flaggedHit":null);
        Save();
        return !Failed;
    }

    static bool ValidTake(string take)
    {
        return !String.IsNullOrWhiteSpace(take) && take.Length<=128;
    }
    public bool CanUndoSample(string take)
    {
        var sample=lastSample;
        return sample!=null && Allows(sample.Rule.App) && Rules.Contains(sample.Rule) &&
            sample.Approved==sample.Rule.Approved && ValidTake(take) && sample.Id==Tag("take",take);
    }
    void RestoreSample()
    {
        var sample=lastSample;
        lastSample=null;
        var rule=sample.Rule;
        if(sample.PriorCount==0){
            Rules.Remove(rule);
            if(sample.Evicted!=null && Rules.Count<MaxRules && Authorized(sample.Evicted.App))
                Rules.Add(sample.Evicted);
        } else {
            rule.Count=sample.PriorCount;
            if(rule.Samples.Count>sample.PriorContexts)
                rule.Samples.RemoveRange(sample.PriorContexts,rule.Samples.Count-sample.PriorContexts);
        }
        Unmark(rule.App,sample.LearnDay,"edited",sample.Reverted?"reverted":null,
               sample.PriorCount==0?"candidate":null);
        if(sample.Marks!=null)Unmark(rule.App,sample.EventDay,sample.Marks);
    }
    public bool UndoSample(string take)
    {
        if(!CanUndoSample(take))return false;
        string source=lastSample.Rule.App;
        RestoreSample();
        Track(source,Today,"sampleUndo");
        return !Failed;
    }

    // Only the caller knows which rules actually changed the result. A
    // generic flag, or a suggestion merely offered to the model, is not a miss.
    public int Penalize(IEnumerable<MemoryRule> rules,string take)
    {
        if(!Enabled || Failed || rules==null || !ValidTake(take))return 0;
        var id=Tag("take",take);
        string denial=Tag("negative",take);
        if(recentTakes.Contains(denial))return 0;
        var changes=rules.Where(r=>r!=null && Rules.Contains(r) && r.Approved &&
                !r.Paused && Ready(r) && Allows(r.App)).Distinct()
            .Select(r=>new Change{Rule=r,Mistakes=r.Mistakes,Fixed=r.Fixed,Global=r.Global}).ToArray();
        if(changes.Length==0)return 0;
        // A reversal is evidence against the applied correction. Do not
        // learn its inverse, even if the edit callback arrived first.
        if(CanUndoSample(take))RestoreSample();
        if(!recentTakes.Contains(id))RememberTake(id);
        RememberTake(denial);
        foreach(var c in changes){
            var r=c.Rule;
            r.Mistakes++;
            r.Fixed=false;
            r.Paused=r.Mistakes>=2 || r.Kind=="style";
        }
        lastPenalty=new PenaltyReceipt{Id=id,Changes=changes};
        Save();
        return Failed?0:changes.Length;
    }
    public bool UndoPenalty(string take,string eventApp=null)
    {
        var receipt=lastPenalty;
        if(!Enabled || Failed || receipt==null || !ValidTake(take) || receipt.Id!=Tag("take",take) ||
           receipt.Changes.Any(c=>!Rules.Contains(c.Rule) || !Allows(c.Rule.App) || !c.Rule.Approved ||
            c.Rule.Fixed || c.Rule.Global!=c.Global || c.Rule.Mistakes!=c.Mistakes+1 ||
            c.Rule.Paused!=(c.Rule.Kind=="style" || c.Mistakes>=1)))return false;
        foreach(var c in receipt.Changes){
            c.Rule.Mistakes=c.Mistakes;
            c.Rule.Fixed=c.Fixed;
            c.Rule.Paused=false;
        }
        lastPenalty=null;
        recentTakes.Remove(Tag("negative",take));
        Track(eventApp,Today,"penaltyUndo");
        return !Failed;
    }

    void PruneBreakdown()
    {
        foreach(var day in days){
            if(day.ByApp==null)continue;
            foreach(var path in day.ByApp.Keys.ToArray()){
                var row=day.ByApp[path];
                if(!Authorized(path) || row==null || row.Any(p=>!ExtraKeys.Contains(p.Key) || p.Value<0))
                    day.ByApp.Remove(path);
            }
        }
    }

    // Include a late result in the same day as the delivery.
    public int DayIndex {get{return Today;}}
    public void Track(string app,int date,params string[] events)
    {
        if(!Enabled || Failed || events==null)return;
        int now=Today;
        var day=date==now ? CurrentDay() : days.Find(d=>d.Date==date && date==now-1);
        if(day==null)return;
        bool changed=false;
        foreach(var key in events){
            if(key==null || (!ExtraKeys.Contains(key) && !Keys.Contains(key)))continue;
            changed=true;
            Increment(day.Totals,key);
            if(!ExtraKeys.Contains(key) || !Authorized(app))continue;
            if(day.ByApp==null)day.ByApp=new Dictionary<string,Dictionary<string,int>>();
            Dictionary<string,int> row;
            if(!day.ByApp.TryGetValue(app,out row))
                day.ByApp[app]=row=new Dictionary<string,int>();
            Increment(row,key);
        }
        if(changed){
            CaptureMarks(app,date,events);
            Save();
        }
    }

    static void Increment(Dictionary<string,int> row,string key)
    {
        int n;
        row.TryGetValue(key,out n);
        if(n<Int32.MaxValue)row[key]=n+1;
    }

    public int Metric(string app,string key,int span=30,int offset=0)
    {
        if(span<1 || offset<0 || span+offset>30 || !ExtraKeys.Contains(key) ||
           (app!=null && !Authorized(app)))return 0;
        int end=Today-offset;
        long sum=0;
        foreach(var d in days){
            if(d.Date>end || d.Date<=end-span)continue;
            var row=d.Totals;
            if(app!=null && (d.ByApp==null || !d.ByApp.TryGetValue(app,out row)))continue;
            int n;
            if(row.TryGetValue(key,out n))sum+=n;
        }
        return (int)Math.Min(Int32.MaxValue,sum);
    }
}
