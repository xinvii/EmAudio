using System;
using System.Collections.Generic;
using System.Linq;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

/// <summary>
/// The notifications of the real Windows. It only tells programs from the Store when one comes, so they have to be read again and again.
/// Nor does it let others clear all of them at once, so they are taken away one by one.
/// </summary>
sealed class WindowsNotices : INotices
{
    readonly object reading = new object();
    readonly AppLooks apps = new AppLooks();

    public NoticeList Read()
    {
        lock (reading)
        {
            var list = new NoticeList { Quiet = QuietHours.IsOn };
            var listener = UserNotificationListener.Current;
            var access = listener.GetAccessStatus();
            if (access == UserNotificationListenerAccessStatus.Unspecified) access = Runtime.Wait(listener.RequestAccessAsync());
            list.Allowed = access == UserNotificationListenerAccessStatus.Allowed;
            if (!list.Allowed) return list;
            foreach (var one in Runtime.Wait(listener.GetNotificationsAsync(NotificationKinds.Toast)))
            {
                try { if (Read(one) is Notice notice) list.Items.Add(notice); }
                catch (Exception) { } // it can be gone by now
            }
            list.Items = list.Items.OrderByDescending(notice => notice.Time).ToList();
            return list;
        }
    }

    Notice Read(UserNotification one)
    {
        var texts = one.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements()
            .Select(element => element.Text?.Trim()).Where(text => !string.IsNullOrEmpty(text)).ToList();
        if (texts == null || texts.Count == 0) return null;
        string id = null, name = null;
        // Windows doesn't know these of every program.
        try { id = one.AppInfo.AppUserModelId; }
        catch (Exception) { }
        try { name = one.AppInfo.DisplayInfo.DisplayName; }
        catch (Exception) { }
        if (string.IsNullOrWhiteSpace(id)) id = null;
        if (string.IsNullOrWhiteSpace(name)) name = null;
        var look = id == null ? (name ?? UiLanguage.Text("其他应用", "Another app"), null) : apps.Of(id, name);
        return new Notice
        {
            Id = one.Id, AppId = id, App = look.Item1, Icon = look.Item2, Title = texts[0], Text = string.Join("\n", texts.Skip(1)),
            Time = one.CreationTime.LocalDateTime,
        };
    }

    public void Remove(IEnumerable<uint> ids)
    {
        lock (reading)
        {
            var listener = UserNotificationListener.Current;
            Exception failure = null;
            foreach (uint id in ids)
            {
                try { listener.RemoveNotification(id); }
                catch (Exception e) { failure = e; }
            }
            if (failure == null) return;
            // One that was gone already is no failure.
            var left = Runtime.Wait(listener.GetNotificationsAsync(NotificationKinds.Toast)).Select(one => one.Id);
            if (left.Intersect(ids).Any()) throw failure;
        }
    }

    public void SetQuiet(bool on) => QuietHours.Set(on);
}
