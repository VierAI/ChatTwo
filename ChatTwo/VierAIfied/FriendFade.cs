// VierAI-fied fork support (AI generated code, written for this fork).
// Friends' messages for the window fade: a small cache of the local player's friend list (content IDs and
// name + home world), rebuilt from the game's friend list at most every few seconds, and a per-message
// answer that is only recomputed when that cache changes. A list that is not loaded yet counts as no friends.
using System.Diagnostics;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using FFXIVClientStructs.FFXIV.Client.UI.Info;

namespace ChatTwo.VierAIfied;

internal static class FriendFade
{
    private const double RefreshSeconds = 5;
    private const int MaxRemembered = 20_000;

    private static readonly Stopwatch SinceRefresh = new();
    private static readonly HashSet<ulong> ContentIds = [];
    private static readonly HashSet<(string Name, uint World)> NamesWorlds = [];
    private static int Version; // bumped whenever the friend set changes
    private static ulong Signature; // cheap fingerprint of the last read list
    private static readonly Dictionary<Guid, (int Version, bool Friend)> Answers = new();

    // Framework/draw thread only (the friend list lives in game memory).
    public static void Refresh()
    {
        if (SinceRefresh.IsRunning && SinceRefresh.Elapsed.TotalSeconds < RefreshSeconds)
            return;
        SinceRefresh.Restart();

        try
        {
            ReadList();
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Friend list read failed; treating as no friends");
            SetEmpty();
        }
    }

    private static unsafe void ReadList()
    {
        var proxy = InfoProxyFriendList.Instance();
        if (proxy == null)
        {
            SetEmpty();
            return;
        }

        var span = proxy->CharDataSpan;
        ulong signature = (ulong)span.Length * 0x9E3779B97F4A7C15UL;
        foreach (ref readonly var f in span)
            signature = (signature ^ f.ContentId ^ ((ulong)f.HomeWorld << 48)) * 0x100000001B3UL;

        if (signature == Signature && ContentIds.Count + NamesWorlds.Count > 0 == span.Length > 0)
            return;

        ContentIds.Clear();
        NamesWorlds.Clear();
        foreach (ref readonly var f in span)
        {
            if (f.ContentId != 0)
                ContentIds.Add(f.ContentId);
            var name = f.NameString;
            if (!string.IsNullOrWhiteSpace(name) && f.HomeWorld != 0)
                NamesWorlds.Add((name, f.HomeWorld));
        }

        Signature = signature;
        Version++;
        Answers.Clear();
    }

    private static void SetEmpty()
    {
        if (ContentIds.Count == 0 && NamesWorlds.Count == 0)
            return;
        ContentIds.Clear();
        NamesWorlds.Clear();
        Signature = 0;
        Version++;
        Answers.Clear();
    }

    // True when the message's sender is on the friend list (by content ID, else by name and home world).
    public static bool IsFriend(Message message)
    {
        if (ContentIds.Count == 0 && NamesWorlds.Count == 0)
            return false;

        if (Answers.TryGetValue(message.Id, out var known) && known.Version == Version)
            return known.Friend;

        var friend = Compute(message);
        if (Answers.Count >= MaxRemembered)
            Answers.Clear();
        Answers[message.Id] = (Version, friend);
        return friend;
    }

    private static bool Compute(Message message)
    {
        var player = SenderPlayer(message);
        if (player == null)
            return false; // system lines and the like

        if (message.ContentId != 0 && ContentIds.Contains(message.ContentId))
            return true;

        var name = player.PlayerName;
        var world = player.World.RowId;
        return !string.IsNullOrEmpty(name) && world != 0 && NamesWorlds.Contains((name, world));
    }

    private static PlayerPayload? SenderPlayer(Message message)
    {
        foreach (var chunk in message.Sender)
            if (chunk.Link is PlayerPayload p)
                return p;
        try
        {
            foreach (var payload in message.SenderSource.Payloads)
                if (payload is PlayerPayload p)
                    return p;
        }
        catch
        {
            // a malformed stored sender: not a friend
        }
        return null;
    }
}
