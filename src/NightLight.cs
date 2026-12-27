using System;
using System.Linq;
using Microsoft.Win32;

/// <summary>
/// The night light. Windows has no interface for it, so this reads and changes the record in the registry where Windows
/// keeps its state, and which it watches. The layout isn't documented; a record that looks different is left alone.
/// </summary>
static class NightLight
{
    const string Key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\"
        + @"default$windows.data.bluelightreduction.bluelightreductionstate\windows.data.bluelightreduction.bluelightreductionstate";

    static readonly byte[] Mark = { 0x43, 0x42, 0x01, 0x00 };
    const int TimeAt = 10, TimeLength = 5, LengthAt = 18, InnerMarkAt = 19, StateAt = 23;

    /// <summary>Whether it is on, or null when that can't be told.</summary>
    public static bool? IsOn => Registry.GetValue(Key, "Data", null) is byte[] record && IsKnown(record) ? IsOnIn(record) : (bool?)null;

    public static void Set(bool on)
    {
        if (!(Registry.GetValue(Key, "Data", null) is byte[] record) || !IsKnown(record))
            throw new InvalidOperationException(UiLanguage.Text("请在 Windows 设置里切换夜间模式。", "Switch the night light in the Windows settings."));
        if (IsOnIn(record) != on) Registry.SetValue(Key, "Data", Change(record, on, DateTimeOffset.UtcNow.ToUnixTimeSeconds()), RegistryValueKind.Binary);
    }

    internal static bool IsKnown(byte[] record) =>
        record.Length > StateAt + 1 && record.Take(4).SequenceEqual(Mark) && record.Skip(InnerMarkAt).Take(4).SequenceEqual(Mark);

    internal static bool IsOnIn(byte[] record) => record[StateAt] == 0x10 && record[StateAt + 1] == 0;

    /// <summary>Two bytes say that it is on, and are missing when it is off. Windows heeds only a record with a later time.</summary>
    internal static byte[] Change(byte[] record, bool on, long now)
    {
        var head = record.Take(StateAt).ToArray();
        var tail = record.Skip(on ? StateAt : StateAt + 2);
        head[LengthAt] = (byte)(head[LengthAt] + (on ? 2 : -2));
        long before = 0;
        for (int i = 0; i < TimeLength; i++) before |= (long)(head[TimeAt + i] & 0x7F) << (7 * i);
        long time = Math.Max(now, before + 1);
        for (int i = 0; i < TimeLength; i++) head[TimeAt + i] = (byte)((int)(time >> (7 * i) & 0x7F) | (i < TimeLength - 1 ? 0x80 : 0));
        return head.Concat(on ? new byte[] { 0x10, 0x00 } : new byte[0]).Concat(tail).ToArray();
    }
}
