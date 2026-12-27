using System;
using System.Collections.Generic;
using System.Windows.Media;

/// <summary>A notification that waits in Windows' notification centre.</summary>
sealed class Notice
{
    public uint Id;
    /// <summary>The program that sent it: its ID, by which Windows can start it, or null, its name, and its icon or null.</summary>
    public string AppId, App;
    public ImageSource Icon;
    public string Title, Text;
    public DateTime Time;
}

sealed class NoticeList
{
    /// <summary>The newest first.</summary>
    public List<Notice> Items = new List<Notice>();
    /// <summary>Whether Windows lets programs read the notifications.</summary>
    public bool Allowed = true;
    /// <summary>Whether "do not disturb" is on, or null if Windows doesn't say.</summary>
    public bool? Quiet;
}

/// <summary>The notifications of all programs. Everything here can take a while, so it is for background threads.</summary>
interface INotices
{
    NoticeList Read();
    void Remove(IEnumerable<uint> ids);
    void SetQuiet(bool on);
}
