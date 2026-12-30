using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

internal sealed class Entry
{
    public long At { get; set; }
    public string Raw { get; set; }
    public string Text { get; set; }
    public bool Pending { get; set; }
}
internal sealed class Journal
{
    public readonly List<Entry> Items = new List<Entry>();
    public int Hours = 24;
    public string Language = "zh";
    public bool PasteAll = true;
    public bool PasteOnly;
    public bool HideLoadTip, HideEdgeTip, Denoise;
    public bool Failed;
    readonly JavaScriptSerializer serializer = new JavaScriptSerializer();
    readonly string file, settings;
    public static readonly int[] Options = { 0, -1, 1, 24, 168, 720, -2 };
    public Journal(string root)
    {
        file = Path.Combine(root,"recent.dpapi");
        settings = Path.Combine(root,"interface.json");
        try {
            Directory.CreateDirectory(root);
            if (File.Exists(settings)) {
                var prefs = serializer.Deserialize<Dictionary<string,object>>(File.ReadAllText(settings));
                string id = prefs["language"] as string;
                if (id == "en" || id == "ja") Language = id;
                int n = Convert.ToInt32(prefs["hours"]);
                if (Options.Contains(n)) Hours = n;
                PasteAll = !prefs.ContainsKey("pasteAllApps") || (bool)prefs["pasteAllApps"];
                HideEdgeTip = prefs.ContainsKey("hideEdgeTip") && Object.Equals(prefs["hideEdgeTip"],true);
                Denoise = prefs.ContainsKey("denoise") && Object.Equals(prefs["denoise"],true);
                HideLoadTip = prefs.ContainsKey("hideLoadTip") && Object.Equals(prefs["hideLoadTip"],true);
                PasteOnly = PasteAll && prefs.ContainsKey("pasteOnly") && (bool)prefs["pasteOnly"];
            }
            if (File.Exists(file)) {
                if (Hours == 0 || Hours == -1) { File.Delete(file); return; }
                var bytes = ProtectedData.Unprotect(File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser);
                Items.AddRange(serializer.Deserialize<List<Entry>>(Encoding.UTF8.GetString(bytes)));
                if (Prune(DateTime.UtcNow)) Save();
            }
        } catch { Failed = true; Hours = -1; }
    }

    static void Write(string path, byte[] data)
    {
        string tmp = path + ".new";
        try {
            File.WriteAllBytes(tmp, data);
            if (File.Exists(path)) File.Replace(tmp,path,null);
            else File.Move(tmp,path);
        } finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
    public void Preferences()
    {
        try {
            Write(settings,Encoding.UTF8.GetBytes(serializer.Serialize(new {
                language = Language, hours = Hours, pasteAllApps = PasteAll, pasteOnly = PasteOnly, hideLoadTip = HideLoadTip, hideEdgeTip = HideEdgeTip, denoise = Denoise })));
        } catch { Failed = true; }
    }
    public bool Expired(Entry item, DateTime now)
    {
        return Hours > 0 && item.At <= now.AddHours(-Hours).Ticks;
    }
    public bool Prune(DateTime now)
    {
        int old = Items.Count;
        Items.RemoveAll(i => i == null || i.Raw == null || i.Text == null || i.At <= 0 ||
            i.At > DateTime.MaxValue.Ticks || Hours == 0 || Expired(i,now));
        if (Items.Count > 20) Items.RemoveRange(20, Items.Count-20);
        return old != Items.Count;
    }
    public void Add(Entry item)
    {
        if (Hours == 0) return;
        Items.Insert(0,item);
        Save();
    }
    public void Save()
    {
        Prune(DateTime.UtcNow);
        try {
            if (Items.Count == 0 || Hours == -1) {
                if (File.Exists(file)) File.Delete(file);
            } else {
                var data = Encoding.UTF8.GetBytes(serializer.Serialize(Items));
                Write(file, ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser));
            }
        } catch { Failed = true; }
    }
}
