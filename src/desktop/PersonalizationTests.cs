using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Map=System.Collections.Generic.Dictionary<string,object>;

internal sealed partial class Panel
{
    void CheckContextReceipt(Map data,string before,string after)
    {
        StopLearningWatch(true);learning.Clear();learning.Enabled=true;
        learningApp=takeScope="@pad"; learningTicket="evidence";
        current=countedEntry=new Entry{Raw=before,Text=before};
        takeDay=learning.DayIndex;
        Action<string> accept,signal;
        ObservationHandlers(true,true,before,out accept,out signal);
        signal("bound");signal("edited");accept(after);
        if(learning.Rules.Count!=1 || !CanSkipTake())throw new InvalidOperationException("Cannot withdraw learned word");
        SkipTake(current);SkipTake(current);
        if(learning.Rules.Count!=0 || learning.Total("edited",1)!=0 || learning.Metric("@pad","seenEdit")!=0 ||
           learning.Metric("@pad","sampleUndo")!=1 || learning.Metric("@pad","cancelLearning")!=1)throw new InvalidOperationException("Reversal count");
        StopLearningWatch(true);
        for(int i=0;i<3;i++){
            string prefix=i==1?"现在":"";
            learning.Learn("@pad",prefix+before,prefix+before,prefix+after,true,"xx"+i);
        }
        var word=learning.Rules.Single();
        word.Approved=true;
        learningApp="@pad";learningTicket="ctx";offered=learning.Hints("@pad");
        data["learnTicket"]=learningTicket;data["softSelected"]=1;data["softHits"]="0";
        var raw="嗯，"+before;var result=after;
        ApplyPersonal(data,ref result,ref raw,true);
        if(!contextHit || !learnedHit || beforePersonal!=before || result!=after)
            throw new InvalidOperationException("Context change attributable and reversible");
        current=countedEntry=new Entry{Raw=raw,Text=result};
        takeScope="@pad";
        ObservationHandlers(true,true,after,out accept,out signal);
        signal("bound");signal("edited");accept(before);
        if(!penalizedTake || word.Mistakes!=1 || learning.Rules.Count!=1)
            throw new InvalidOperationException("Specific reversal");
        SkipTake(current);
        if(word.Mistakes!=0 || word.Paused || learning.Metric("@pad","penaltyUndo")!=1)throw new InvalidOperationException("Penalty undo");
        StopLearningWatch(true);
        learningApp=takeScope="@pad";learningTicket="eraser";offered=learning.Hints("@pad");
        data["learnTicket"]=learningTicket;
        ApplyPersonal(data,ref result,ref raw,true);
        current=countedEntry=new Entry{Raw=raw,Text=result};
        int calls=0;
        if(UndoCorrection(current,s=>false) || lastText!=before || current.Text!=after || word.Mistakes!=0)
            throw new InvalidOperationException("Unverified correction must only preview");
        Func<string,bool> apply=s=>{calls++;return s==before;};
        if(!UndoCorrection(current,apply) || current.Raw!=raw || current.Text!=before ||
           current.Raw==current.Text || UndoCorrection(current,apply) || word.Mistakes!=1 || calls!=1)
            throw new InvalidOperationException("Undo only personal edit once, preserve AI cleanup");
        SkipTake(current);
        if(word.Mistakes!=0 || !correctionUndone || current.Text!=before)
            throw new InvalidOperationException("Don't change displayed text when undoing a learning penalty");
        ClearResult();
        StopLearningWatch(true);
    }

    // Called only by --render with a temporary profile. Never observes a live editor.
    void CheckPersonal()
    {
        if(!CheckRuleRoundTrip())throw new InvalidOperationException("End-to-end correction self-test failed");
        var previous=current;
        const string before="请打开飞叔应用。", after="请打开飞书应用。";
        var data=new Map{{"learnTicket","take"},{"learnMode","local"},{"aiRequested",true},{"localEdit",true}};
        BeginPersonal(data);
        if(SameTake(data) || FeedbackDue())throw new InvalidOperationException("Inactive default");
        learning.Enabled=true;
        learning.Apps.Add(@"C:\Fixture\notepad.exe");
        learningTicket="take";
        current=new Entry{Raw=before,Text=before};
        for(int i=0;i<20;i++){
            RecordPersonal(data,false,i<2,i<2?"C02":"S10");
            if(FeedbackDue())throw new InvalidOperationException("Premature invitation");
        }
        var row=(StackPanel)Toolbar(current,false).Child;
        var flag=row.Children.OfType<Button>().Single(b=>b.Name=="Issue");
        flag.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        if(learning.Total("issue",1)!=1)throw new InvalidOperationException("Flag not recorded");
        flag.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        if(learning.Total("issue",1)!=0 || learning.Total("pasteIssue",1)!=0 || learning.Metric(null,"flagged")!=0)
            throw new InvalidOperationException("Flag not undone");
        flag.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        if(learning.Total("issue",1)!=1 || learning.Total("dictation",1)!=20 ||
           learning.Total("clipboardFailure",1)!=2 || learning.Total("pasteIssue",1)!=1 ||
           learning.Total("failure",1)!=2 || learning.Total("unverified",1)!=18 || FeedbackDue())
            throw new InvalidOperationException("Issue deduplication or outcome counts");
        RecordPersonal(data,false,true);
        if(!FeedbackDue())throw new InvalidOperationException("Missing invitation");
        PostponeFeedback(false);
        if(FeedbackDue())throw new InvalidOperationException("Invitation cooldown");
        learning.NextAskUtc=0;
        PostponeFeedback(true);
        learning.NextAskUtc=0;
        if(FeedbackDue())throw new InvalidOperationException("Opt out ignored");
        for(int i=0;i<3;i++) {
            string prefix=i==1?"现在":"";
            learning.Learn("@pad",prefix+before,prefix+before,prefix+after,true);
        }
        learningApp="@pad";
        string text=before,original=null;
        ApplyPersonal(data,ref text,ref original,true);
        if(text!=before || original!=null)throw new InvalidOperationException("Unconfirmed rule");
        var approved=learning.Rules.Single();
        approved.Approved=true;
        ApplyPersonal(data,ref text,ref original,true);
        if(text!=before || learnedHit || learning.Hints("@pad").Single()!=approved)
            throw new InvalidOperationException("Hints became literal");
        approved.Fixed=true;
        data["localEdit"]=false;
        ApplyPersonal(data,ref text,ref original,true);
        data["localEdit"]=true;
        data["learnTicket"]="stale";
        ApplyPersonal(data,ref text,ref original,true);
        if(text!=before || original!=null)throw new InvalidOperationException("Stale or raw application");
        data["learnTicket"]="take";
        ApplyPersonal(data,ref text,ref original,true);
        if(text!=after || original!=before)throw new InvalidOperationException("Original not preserved");
        current=new Entry{Raw=original,Text=text};
        RecordPersonal(data,true,false,"S13");
        if(learning.Metric("@pad","hit",1)!=1 || learning.Metric("@pad","sentHit")!=1 ||
           learning.Metric("@pad","verifiedHit")!=0 || learning.Metric("@pad","unmatched")!=1 ||
           learning.Metric(null,"p10Failure")!=3 || learning.Total("p10Denied",1)!=18)
            throw new InvalidOperationException("Unverified delivery credited as verified or incorrect denominators");
        string report=FeedbackSummary();
        if(report.Contains("飞书") || report.Contains("飞叔") || report.Contains("Fixture") ||
            report.Contains("notepad") || report.Contains("@pad"))throw new InvalidOperationException("Private report field");
        StopLearningWatch();
        learning.Clear();
        learning.Enabled=true;
        // Exercise the same handlers used by the real editor. Duplicate, stale and
        // out-of-order callbacks must not create evidence or inflate the report.
        for(int i=0;i<4;i++){
            string prefix=i==1?"今天":i==3?"明天":"";
            string start=prefix+before, end=prefix+after;
            learningApp="@pad";learningTicket="test"+i;
            data["learnTicket"]=learningTicket;
            string printed=start, raw=null;
            ApplyPersonal(data,ref printed,ref raw,true);
            if(printed!=(i==3?end:start))throw new InvalidOperationException("Approval gate or late application");
            current=new Entry{Raw=start,Text=printed};
            takeDay=learning.DayIndex;
            Action<string> accept,signal;
            ObservationHandlers(true,true,printed,out accept,out signal);
            accept(end);
            signal("bound");signal("bound");signal("edited");
            accept(i==3?start:end);
            accept(start+"无关");signal("lost");
            if(i==2){
                var rule=learning.Rules.Single();
                if(!learning.Ready(rule))throw new InvalidOperationException("Candidate missing");
                rule.Fixed=rule.Approved=true;
                learning.Save();
            }
            StopLearningWatch();
            signal("bound");accept(end);
        }
        foreach(string metric in new[]{"bound=4","signal=4","seenEdit=4","readyNow=1","verifiedHit=1",
                                      "reversedHit=1","changedHit=1","lost=0"}){
            string[] pair=metric.Split('=');
            if(learning.Metric("@pad",pair[0])!=Int32.Parse(pair[1]))
                throw new InvalidOperationException("Delivery or edit count "+metric);
        }
        CheckContextReceipt(data,before,after);
        current=previous;
        learning.Clear();
        learning.Enabled=true;
        for(int i=0;i<3;i++)learning.Count("dictation","issue","typingIssue");
        if(!FeedbackDue())throw new InvalidOperationException("User-initiated pattern ignored");
        PostponeFeedback(false);
        if(FeedbackDue())throw new InvalidOperationException("Early invitation cooldown");
        learning.Clear();
        PersonalNotice();
    }
}
