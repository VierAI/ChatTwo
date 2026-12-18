// VierAI-fied (AI generated code): QuickSymbols support for the Chat 2 input.
// QuickSymbols cannot type into another plugin's ImGui input (clicking its picker ends this input's focus and ImGui
// gives no way to write into a deactivated widget). Its documented IPC hands the chosen symbol back instead:
//   - while our input is active we send the QuickSymbols.WatchInput heartbeat, so QuickSymbols' own hotkey opens
//     its picker for us (and /qs opens it for the chat input used last), and we snapshot any active temporary channel
//     / tell reply target on the active tab before focus loss resets it;
//   - VierAIfied 1.41.2.15: QuickSymbolsButton calls OpenPicker(h, activeTab) -> QuickSymbols.OpenPicker("ChatTwo")
//     to open the picker directly for that input, preserving an active temp-channel snapshot across button focus loss;
//   - QuickSymbols.SymbolSelected(owner, symbol) strips C0/DEL control chars, caps the pending buffer at MaxBytes
//     (500 UTF-8 bytes) and stamps pendingAt (symbols older than 10 s are dropped; temp snapshots expire after 60 s);
//   - BeforeInput inserts the pending symbol at the last caret UTF-8 byte offset, restores the snapshotted temporary
//     channel / tell reply target on the matching tab right before refocusing, and hands focus back via Activate / ActivatePos.
//     If insertion is refused (disabled input or >500 bytes), the temp snapshot is kept for a subsequent valid pick.
// Nothing happens when QuickSymbols is not installed (HasFunction is false, no exceptions per frame).
using System;
using System.Collections.Generic;
using System.Text;
using ChatTwo.Code;
using ChatTwo.GameFunctions.Types;
using ChatTwo.Ui.Handler;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace ChatTwo.VierAIfied;

internal static class QuickSymbolsBridge
{
    internal const string Owner = "ChatTwo";
    // Dalamud.Bindings.ImGui reserves maxLength + 1 bytes for InputText* (BufSize = 501 => max 500 content bytes),
    // matching Editor.Draw(..., 500, ...) in InputHandler.
    private const int MaxBytes = 500;
    private const long PendingTimeoutMs = 10_000;
    // VierAIfied 1.41.2.15: allow the user time to browse the picker before an idle temp-channel snapshot expires,
    // without letting an old click-away snapshot hijack a much later /qs or left-open picker symbol.
    private const long TempSnapshotTimeoutMs = 60_000;
    private const long AvailabilityRefreshMs = 1_000;
    private const string QuickSymbolsForkName = "QuickSymbolsVierAIfied";
    private const string QuickSymbolsUpstreamName = "QuickSymbols";

    private static readonly object Gate = new();
    private static ICallGateSubscriber<string, bool>? watch;
    private static ICallGateSubscriber<string, string, object?>? selected;
    private static ICallGateSubscriber<string, bool>? openPicker;
    private static Action<string, string>? onSelected;
    private static InputHandler? target;
    private static string? pending;
    private static long pendingAt;
    private static Tab? snapTab;
    private static bool snapUseTemp;
    private static InputChannel snapTempChannel = InputChannel.Invalid;
    private static TellTarget? snapTempTellTarget;
    private static long snapAt;
    private static int snapActiveFrame = -10;
    private static InputHandler? buttonPressTarget;
    private static Tab? buttonPressTab;
    private static long lastPluginCheckAt;
    private static bool hasCheckedPlugin;
    private static bool pluginLoaded;
    private static bool loggedSubscribeError;

    private static void ClearTempSnapshotLocked()
    {
        snapTab = null;
        snapUseTemp = false;
        snapTempChannel = InputChannel.Invalid;
        snapTempTellTarget = null;
        snapAt = 0;
        snapActiveFrame = -10;
        buttonPressTarget = null;
        buttonPressTab = null;
    }

    private static void CaptureTempSnapshotLocked(Tab tab, long now, int frame)
    {
        var ch = tab.CurrentChannel;
        if (ch.UseTempChannel)
        {
            snapTab = tab;
            snapUseTemp = true;
            snapTempChannel = ch.TempChannel;
            snapAt = now;
            if (frame >= 0)
                snapActiveFrame = frame;
            var tt = ch.TempTellTarget;
            if (tt == null)
            {
                snapTempTellTarget = null;
            }
            else if (snapTempTellTarget == null
                || snapTempTellTarget.Name != tt.Name
                || snapTempTellTarget.World != tt.World
                || snapTempTellTarget.ContentId != tt.ContentId
                || snapTempTellTarget.Reason != tt.Reason)
            {
                snapTempTellTarget = tt.Clone();
            }
        }
        else
        {
            ClearTempSnapshotLocked();
        }
    }

    private static bool IsTempSnapshotValidLocked(Tab tab, long now)
        => snapUseTemp && ReferenceEquals(snapTab, tab) && now - snapAt <= TempSnapshotTimeoutMs;

    private static bool IsQuickSymbolsName(string? name)
        => string.Equals(name, QuickSymbolsForkName, StringComparison.OrdinalIgnoreCase)
           || string.Equals(name, QuickSymbolsUpstreamName, StringComparison.OrdinalIgnoreCase);

    private static bool IsPluginLoaded()
    {
        var now = Environment.TickCount64;
        if (hasCheckedPlugin && now - lastPluginCheckAt < AvailabilityRefreshMs)
            return pluginLoaded;

        lastPluginCheckAt = now;
        hasCheckedPlugin = true;
        var found = false;
        try
        {
            var plugins = Plugin.Interface.InstalledPlugins;
            if (plugins is IReadOnlyList<IExposedPlugin> list)
            {
                for (var i = 0; i < list.Count; i++)
                {
                    var p = list[i];
                    if (p.IsLoaded && IsQuickSymbolsName(p.InternalName))
                    {
                        found = true;
                        break;
                    }
                }
            }
            else
            {
                foreach (var p in plugins)
                {
                    if (p.IsLoaded && IsQuickSymbolsName(p.InternalName))
                    {
                        found = true;
                        break;
                    }
                }
            }
        }
        catch
        {
            found = false;
        }

        pluginLoaded = found;
        return found;
    }

    private static string StripControlChars(string s)
    {
        var hasControl = false;
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c < 0x20 || c == 0x7F)
            {
                hasControl = true;
                break;
            }
        }

        if (!hasControl) return s;

        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c >= 0x20 && c != 0x7F)
                sb.Append(c);
        }

        return sb.ToString();
    }

    private static void OnSymbolSelected(string owner, string symbol)
    {
        if (owner != Owner || string.IsNullOrEmpty(symbol)) return;
        var clean = StripControlChars(symbol);
        if (clean.Length == 0) return;

        var addBytes = Encoding.UTF8.GetByteCount(clean);
        if (addBytes > MaxBytes) return;

        var now = Environment.TickCount64;
        lock (Gate)
        {
            if (target == null) return;
            if (pending != null && now - pendingAt > PendingTimeoutMs)
            {
                pending = null;
                pendingAt = 0;
                ClearTempSnapshotLocked();
            }
            else if (snapUseTemp && now - snapAt > TempSnapshotTimeoutMs)
            {
                ClearTempSnapshotLocked();
            }

            var curBytes = pending == null ? 0 : Encoding.UTF8.GetByteCount(pending);
            if (curBytes + addBytes > MaxBytes) return;

            pending = pending == null ? clean : pending + clean; // applied on target's next input frame
            pendingAt = now;
        }
    }

    private static void Ensure()
    {
        if (watch != null) return;
        ICallGateSubscriber<string, bool>? w = null;
        ICallGateSubscriber<string, string, object?>? s = null;
        ICallGateSubscriber<string, bool>? o = null;
        Action<string, string>? cb = null;
        var subscribed = false;
        try
        {
            w = Plugin.Interface.GetIpcSubscriber<string, bool>("QuickSymbols.WatchInput");
            s = Plugin.Interface.GetIpcSubscriber<string, string, object?>("QuickSymbols.SymbolSelected");
            o = Plugin.Interface.GetIpcSubscriber<string, bool>("QuickSymbols.OpenPicker");
            cb = OnSymbolSelected;
            s.Subscribe(cb);
            subscribed = true;
            watch = w;
            selected = s;
            openPicker = o;
            onSelected = cb;
            loggedSubscribeError = false;
        }
        catch (Exception ex)
        {
            if (subscribed && s != null && cb != null)
            {
                try { s.Unsubscribe(cb); }
                catch { /* ignore */ }
            }
            watch = null;
            selected = null;
            openPicker = null;
            onSelected = null;
            if (!loggedSubscribeError)
            {
                loggedSubscribeError = true;
                Plugin.Log.Warning(ex, "QuickSymbols bridge could not subscribe");
            }
        }
    }

    /// <summary>VierAIfied 1.41.2.15: returns true only when QuickSymbols is installed, loaded and provides OpenPicker.</summary>
    internal static bool IsOpenPickerAvailable()
    {
        if (!IsPluginLoaded()) return false;
        Ensure();
        try
        {
            return openPicker is { HasFunction: true };
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Hook before the input is drawn: applies a symbol QuickSymbols sent for this input.</summary>
    internal static void BeforeInput(InputHandler h, bool enabled, Tab tab)
    {
        string? sym;
        Tab? restoreTab = null;
        var restoreTemp = false;
        var restoreChannel = InputChannel.Invalid;
        TellTarget? restoreTell = null;

        var now = Environment.TickCount64;
        lock (Gate)
        {
            if (snapUseTemp && now - snapAt > TempSnapshotTimeoutMs)
                ClearTempSnapshotLocked();

            if (pending == null) return;
            if (now - pendingAt > PendingTimeoutMs)
            {
                pending = null;
                pendingAt = 0;
                ClearTempSnapshotLocked();
                return;
            }

            if (target != h) return;

            sym = pending;
            pending = null;
            pendingAt = 0;

            if (snapUseTemp && ReferenceEquals(snapTab, tab))
            {
                restoreTab = snapTab;
                restoreTemp = true;
                restoreChannel = snapTempChannel;
                restoreTell = snapTempTellTarget?.Clone();
            }
        }

        sym = StripControlChars(sym);
        if (sym.Length == 0 || !enabled) return;

        var bytes = Encoding.UTF8.GetBytes(h.ChatInput ?? string.Empty);
        var add = Encoding.UTF8.GetBytes(sym);
        if (bytes.Length + add.Length > MaxBytes) return; // refuse whole insert; never split UTF-8

        lock (Gate)
        {
            if (target == h)
                ClearTempSnapshotLocked();
        }

        if (restoreTemp && ReferenceEquals(restoreTab, tab))
        {
            // Intentionally do NOT call SetChannelWithExtraChat here: it invokes RaptureShellModule->ChangeChatChannel
            // -> ChangeChannelNameDetour, which replaces Plugin.CurrentTab.CurrentChannel with a new permanent UsedChannel
            // (wiping UseTempChannel/TempChannel/TempTellTarget) and targets Plugin.CurrentTab rather than a popout tab.
            // Chat 2's own temp-channel activation in ChatLog.Window.cs sets these three fields directly without calling it.
            var ch = restoreTab.CurrentChannel;
            if (!ch.UseTempChannel)
            {
                ch.UseTempChannel = true;
                ch.TempChannel = restoreChannel;
                ch.TempTellTarget = restoreTell;
            }
        }

        var pos = Math.Clamp(h.CursorPos, 0, bytes.Length);
        while (pos > 0 && pos < bytes.Length && (bytes[pos] & 0xC0) == 0x80) pos--; // never split a UTF-8 sequence
        var merged = new byte[bytes.Length + add.Length];
        Buffer.BlockCopy(bytes, 0, merged, 0, pos);
        Buffer.BlockCopy(add, 0, merged, pos, add.Length);
        Buffer.BlockCopy(bytes, pos, merged, pos + add.Length, bytes.Length - pos);
        h.ChatInput = Encoding.UTF8.GetString(merged);
        var newPos = pos + add.Length;
        h.CursorPos = newPos;
        h.Activate = true;
        h.ActivatePos = newPos;
    }

    /// <summary>Hook after the input is drawn: heartbeat to QuickSymbols while the input is active.</summary>
    internal static void AfterInput(InputHandler h, bool active, Tab tab)
    {
        if (!active)
        {
            if (ImGui.IsItemDeactivated() &&
                (ImGui.IsKeyDown(ImGuiKey.Escape) || ImGui.IsKeyDown(ImGuiKey.Enter) || ImGui.IsKeyDown(ImGuiKey.KeypadEnter)))
            {
                lock (Gate)
                {
                    if (target == h) ClearTempSnapshotLocked();
                }
            }
            return;
        }

        Ensure();
        var now = Environment.TickCount64;
        var frame = ImGui.GetFrameCount();
        lock (Gate)
        {
            if (target != h)
            {
                target = h;
                pending = null; // discard any unapplied symbol queued for a different or closed input
                pendingAt = 0;
                ClearTempSnapshotLocked();
            }

            buttonPressTarget = null;
            buttonPressTab = null;
            CaptureTempSnapshotLocked(tab, now, frame);
        }

        try
        {
            if (watch is { HasFunction: true }) watch.InvokeFunc(Owner);
        }
        catch
        {
            // QuickSymbols unloaded between the check and the call.
        }
    }

    /// <summary>VierAIfied 1.41.2.15: called on mouse-down on the Quick Symbols button before focus loss clears temp channel.</summary>
    internal static void OnButtonPressed(InputHandler h, Tab tab)
    {
        var now = Environment.TickCount64;
        var frame = ImGui.GetFrameCount();
        lock (Gate)
        {
            if (target == h && tab.CurrentChannel.UseTempChannel)
            {
                CaptureTempSnapshotLocked(tab, now, frame);
                buttonPressTarget = h;
                buttonPressTab = tab;
            }
            else if (target == h && IsTempSnapshotValidLocked(tab, now) && frame - snapActiveFrame <= 1)
            {
                snapAt = now;
                buttonPressTarget = h;
                buttonPressTab = tab;
            }
            else
            {
                buttonPressTarget = null;
                buttonPressTab = null;
            }
        }
    }

    /// <summary>VierAIfied 1.41.2.15: called when a Quick Symbols button press ends without clicking.</summary>
    internal static void OnButtonCancelled(InputHandler h)
    {
        lock (Gate)
        {
            if (buttonPressTarget == h)
            {
                buttonPressTarget = null;
                buttonPressTab = null;
            }
        }
    }

    /// <summary>VierAIfied 1.41.2.15: sets the target input handler and opens the QuickSymbols picker.</summary>
    internal static void OpenPicker(InputHandler h, Tab tab)
    {
        var now = Environment.TickCount64;
        var frame = ImGui.GetFrameCount();
        lock (Gate)
        {
            if (target != h)
            {
                target = h;
                pending = null;
                pendingAt = 0;
                ClearTempSnapshotLocked();
                if (tab.CurrentChannel.UseTempChannel)
                    CaptureTempSnapshotLocked(tab, now, frame);
            }
            else if (tab.CurrentChannel.UseTempChannel)
            {
                CaptureTempSnapshotLocked(tab, now, frame);
            }
            else if (IsTempSnapshotValidLocked(tab, now) && ((buttonPressTarget == h && ReferenceEquals(buttonPressTab, tab)) || frame - snapActiveFrame <= 1))
            {
                snapAt = now;
            }
            else
            {
                ClearTempSnapshotLocked();
            }

            buttonPressTarget = null;
            buttonPressTab = null;
        }

        Ensure();
        try
        {
            if (openPicker is { HasFunction: true })
                openPicker.InvokeFunc(Owner);
        }
        catch
        {
            // QuickSymbols unloaded between the check and the call.
        }
    }

    /// <summary>Clears target and any pending symbol when an input window (such as a popout) closes.</summary>
    internal static void ClearTarget(InputHandler h)
    {
        lock (Gate)
        {
            if (buttonPressTarget == h)
            {
                buttonPressTarget = null;
                buttonPressTab = null;
            }
            if (target != h) return;
            target = null;
            pending = null;
            pendingAt = 0;
            ClearTempSnapshotLocked();
        }
    }

    internal static void Dispose()
    {
        var s = selected;
        var cb = onSelected;
        watch = null;
        selected = null;
        openPicker = null;
        onSelected = null;
        loggedSubscribeError = false;
        lastPluginCheckAt = 0;
        hasCheckedPlugin = false;
        pluginLoaded = false;
        lock (Gate)
        {
            target = null;
            pending = null;
            pendingAt = 0;
            ClearTempSnapshotLocked();
        }
        try
        {
            if (s != null && cb != null) s.Unsubscribe(cb);
        }
        catch
        {
            // ignore during unload
        }
    }
}
