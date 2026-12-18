using System.Numerics;
using System.Runtime.InteropServices;
using ChatTwo.Code;
using ChatTwo.GameFunctions;
using ChatTwo.GameFunctions.Types;
using ChatTwo.Resources;
using ChatTwo.Util;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Memory;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace ChatTwo.Ui.Handler;

public class InputHandler
{
    public const uint ChatOpenSfx = 35u;
    public const uint ChatCloseSfx = 3u;

    private const ImGuiInputTextFlags InputFlags = ImGuiInputTextFlags.CallbackAlways | ImGuiInputTextFlags.CallbackCharFilter |
                                                   ImGuiInputTextFlags.CallbackCompletion | ImGuiInputTextFlags.CallbackHistory;

    public readonly Plugin Plugin;
    public readonly IChatWindow MainWindow;

    public readonly SendHandler SendHandler;
    // VierAIfied 1.40.9.27: the input is the shared RichChatInput editor (VierAIfied/InputEditor.cs).
    internal readonly RichChatInput.RichInput Editor = new() { MaxLines = 4 };
    private readonly VierAIfiedShared.SpellCheckBox Spell = new(); // VierAIfied: spell checker
    public readonly AutoCompleteHandler AutoCompleteHandler;
    public readonly PayloadHandler PayloadHandler;
    public readonly ChunkHandler ChunkHandler;

    public string ChatInput = string.Empty;

    public bool FocusedPreview;
    public bool Activate;
    public bool InputFocused;

    public bool PlayedClosingSound = true;

    public long FrameTime; // set every frame
    public long LastActivityTime = Environment.TickCount64;

    public int CursorPos;
    public int ActivatePos = -1;

    public readonly string InputHandlerId;

    public InputHandler(IChatWindow mainWindow, Plugin plugin, string id)
    {
        MainWindow = mainWindow;
        Plugin = plugin;
        InputHandlerId = id;

        SendHandler = new SendHandler(plugin);
        Editor.History = new VierAIfied.BacklogHistory(SendHandler);
        Editor.CharAllowed = c => Plugin.Functions.Chat.IsCharValid(c);
        ChunkHandler = new ChunkHandler(plugin);
        PayloadHandler = new PayloadHandler(this);
        AutoCompleteHandler = new AutoCompleteHandler(this);
    }

    public void DrawInputArea(Tab activeTab, float inputWidth, ref bool tellSpecial)
    {
        SendHandler.HistoryTab = activeTab; // VierAIfied: Up/Down history follows the tab being typed in
        var inputType = activeTab.CurrentChannel.UseTempChannel
            ? activeTab.CurrentChannel.TempChannel.ToChatType()
            : activeTab.CurrentChannel.Channel.ToChatType();

        var isCommand = ChatInput.Trim().StartsWith('/');
        if (isCommand)
        {
            var command = ChatInput.Split(' ')[0];
            if (Plugin.Commands.TextCommandChannels.TryGetValue(command, out var channel))
                inputType = channel;

            if (!IsValidCommand(command))
                inputType = ChatType.Error;
        }

        var normalColor = ImGui.GetColorU32(ImGuiCol.Text);
        var inputColour = Plugin.Config.ChatColours.TryGetValue(inputType, out var inputCol) ? inputCol : inputType.DefaultColor();

        if (!isCommand && Plugin.ExtraChat.ChannelOverride is var (_, overrideColour))
            inputColour = overrideColour;

        if (isCommand && Plugin.ExtraChat.ChannelCommandColours.TryGetValue(ChatInput.Split(' ')[0], out var ecColour))
            inputColour = ecColour;

        var qsWidth = VierAIfied.QuickSymbolsButton.ReserveWidth(Plugin); // VierAIfied 1.41.2.15: Quick Symbols button
        var push = inputColour != null;
        using (ImRaii.PushColor(ImGuiCol.Text, push ? ColourUtil.RgbaToAbgr(inputColour!.Value) : 0, push))
        {
            var isChatEnabled = activeTab is { InputDisabled: false };
            if (Spell.TakeReplacement(ref ChatInput, out var spellCursor)) { Activate = true; ActivatePos = spellCursor; } // VierAIfied
            VierAIfied.QuickSymbolsBridge.BeforeInput(this, isChatEnabled, activeTab); // VierAIfied: QuickSymbols
            if (isChatEnabled && (Activate || FocusedPreview))
            {
                FocusedPreview = false;
                ImGui.SetKeyboardFocusHere();
            }

            var chatCopy = ChatInput;
            using (ImRaii.Disabled(!isChatEnabled))
            {
                // VierAIfied 1.40.9.27: RichChatInput editor (word drag, triple-click, Shift+click, Ctrl+Delete, undo/redo,
                // Cut/Copy/Paste menu, history, drafts, drag and drop, soft wrap); Enter, Esc and channels stay below.
                Editor.ReadOnly = !isChatEnabled;
                Editor.Wrap = Plugin.Config.VierAIInputWrap;
                Editor.Drafts = VierAIfied.InputEditor.Drafts;
                Editor.DraftKey = InputHandlerId;
                Editor.Draw("##chat2-input", ref ChatInput, qsWidth > 0f ? MathF.Max(1f, inputWidth - qsWidth) : inputWidth, InputFlags, Callback, 500, isChatEnabled ? "" : Language.ChatLog_DisabledInput);
            }
            var inputActive = ImGui.IsItemActive();
            InputFocused = isChatEnabled && inputActive;
            VierAIfied.QuickSymbolsBridge.AfterInput(this, InputFocused, activeTab); // VierAIfied: QuickSymbols
            VierAIfied.InputJumpToLatest.AfterInput(PayloadHandler, isChatEnabled, inputActive); // VierAIfied 1.40.9.25
            Spell.AfterInput(Editor.Wrap ? Editor.DisplayText : ChatInput, Plugin.Config.VierAISpellCheck && isChatEnabled, Editor.Wrap, "##chat2-input", inputActive ? SpellCursorChar() : -1); // VierAIfied

            var tooltipDraw = Plugin.Config.PreviewPosition is PreviewPosition.Tooltip && Plugin.InputPreview.IsDrawable;
            if (tooltipDraw && ImGui.IsItemHovered())
            {
                ImGui.SetNextWindowSize(new Vector2(500 * ImGuiHelpers.GlobalScale, -1));
                using var tooltip = ImRaii.Tooltip();
                Plugin.InputPreview.DrawPreview();
            }

            if (ImGui.IsItemDeactivated())
            {
                if (ImGui.IsKeyDown(ImGuiKey.Escape))
                {
                    ChatInput = chatCopy;

                    if (activeTab.CurrentChannel.UseTempChannel)
                    {
                        activeTab.CurrentChannel.ResetTempChannel();
                        Plugin.Functions.Chat.SetChannelWithExtraChat(activeTab.CurrentChannel.Channel);
                    }
                }

                if (ImGui.IsKeyDown(ImGuiKey.Enter) || ImGui.IsKeyDown(ImGuiKey.KeypadEnter))
                {
                    Plugin.CommandHelpWindow.IsOpen = false;
                    VierAIfied.InputJumpToLatest.Request(PayloadHandler); // VierAIfied 1.40.9.25: show the message being sent
                    SendHandler.SendChatBox(activeTab, ref ChatInput, ref tellSpecial);

                    if (activeTab.CurrentChannel.UseTempChannel)
                    {
                        activeTab.CurrentChannel.ResetTempChannel();
                        Plugin.Functions.Chat.SetChannelWithExtraChat(activeTab.CurrentChannel.Channel);
                    }
                }
            }

            // Process keybinds that have modifiers while the chat is focused.
            if (inputActive)
            {
                Plugin.Functions.KeybindManager.HandleKeybinds(KeyboardSource.ImGui, true, true);
                LastActivityTime = FrameTime;
            }

            // Only trigger unfocused if we are currently not calling the auto complete
            if (!Activate && !inputActive && AutoCompleteHandler.AutoCompleteInfo == null)
            {
                if (Plugin.Config.PlaySounds && !PlayedClosingSound)
                {
                    PlayedClosingSound = true;
                    unsafe { UIGlobals.PlaySoundEffect(ChatCloseSfx); }
                }

                if (activeTab.CurrentChannel.UseTempChannel)
                {
                    activeTab.CurrentChannel.ResetTempChannel();
                    Plugin.Functions.Chat.SetChannelWithExtraChat(Plugin.CurrentTab.CurrentChannel.Channel);
                }
            }

        }

        VierAIfied.QuickSymbolsButton.Draw(this, activeTab, qsWidth > 0f); // VierAIfied 1.41.2.15: Quick Symbols button
        Spell.DrawPopup(); // VierAIfied
        // VierAIfied 1.40.9.27: Cut/Copy/Paste/Select All, then the upstream "Hide chat"; not when the spelling menu took
        // this right-click.
        Editor.DrawMenu(Spell.RightClickConsumed, () =>
        {
            if (ImGui.Selectable(Language.ChatLog_HideChat))
                MainWindow.CurrentHideState = HideState.User;
        });
    }

    // VierAIfied: CursorPos is a UTF-8 byte offset; the spell checker wants a char index.
    private int SpellCursorChar()
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(ChatInput);
        return System.Text.Encoding.UTF8.GetCharCount(bytes, 0, Math.Clamp(CursorPos, 0, bytes.Length));
    }

    private bool IsValidCommand(string command)
    {
        return Plugin.CommandManager.Commands.ContainsKey(command) || Plugin.Commands.AllCommands.ContainsKey(command);
    }

    private readonly VierAIfiedShared.AtomicPhrases Atomic = new(); // VierAI-fied


    private unsafe int Callback(scoped ref ImGuiInputTextCallbackData data)
    {
        // We play the opening sound here only if closing sound has been played before
        if (Plugin.Config.PlaySounds && PlayedClosingSound)
        {
            PlayedClosingSound = false;
            UIGlobals.PlaySoundEffect(ChatOpenSfx);
        }

        // Set the cursor pos to the user selected
        if (Plugin.InputPreview.SelectedCursorPos != -1)
        {
            data.CursorPos = Plugin.InputPreview.SelectedCursorPos;
            Plugin.InputPreview.SelectedCursorPos = -1;
        }

        CursorPos = data.CursorPos;
        if (data.EventFlag == ImGuiInputTextFlags.CallbackCompletion)
        {
            if (data.CursorPos == 0)
            {
                AutoCompleteHandler.AutoCompleteInfo = new AutoCompleteInfo(string.Empty, data.CursorPos, data.CursorPos);
                AutoCompleteHandler.AutoCompleteOpen = true;
                AutoCompleteHandler.AutoCompleteSelection = 0;

                return 0;
            }

            int white;
            for (white = data.CursorPos - 1; white >= 0; white--)
                if (data.Buf[white] == ' ' || data.Buf[white] == '\n') // VierAIfied: '\n' = a soft line break
                    break;

            var start = data.Buf + white + 1;
            var end = data.CursorPos - white - 1;
            var utf8Message = Marshal.PtrToStringUTF8((nint)start, end);
            var correctedCursor = data.CursorPos - (end - utf8Message.Length);
            // VierAI-fied: a single prefix match is filled in directly in ImGui's buffer.
            if (ChatTwo.VierAIfied.SingleCompletion.TryApplyInCallback(ref data, white + 1, utf8Message))
                return 0;

            AutoCompleteHandler.AutoCompleteInfo = new AutoCompleteInfo(utf8Message, white + 1, correctedCursor);
            AutoCompleteHandler.AutoCompleteOpen = true;
            AutoCompleteHandler.AutoCompleteSelection = 0;
            return 0;
        }

        if (data.EventFlag == ImGuiInputTextFlags.CallbackCharFilter)
            if (!Plugin.Functions.Chat.IsCharValid((char) data.EventChar))
                return 1;

        if (Activate)
        {
            Activate = false;
            data.CursorPos = ActivatePos > -1 ? ActivatePos : ChatInput.Length;
            data.SelectionStart = data.SelectionEnd = data.CursorPos;
            ActivatePos = -1;
        }


        // VierAI-fied: auto-translate phrases act as one block (VierAIfied/AtomicPhrases.cs)
        if (data.EventFlag == ImGuiInputTextFlags.CallbackAlways)
            Atomic.Apply(ref data);

        Plugin.CommandHelpWindow.IsOpen = false;
        var text = MemoryHelper.ReadString((nint) data.Buf, data.BufTextLen).Replace('\n', ' '); // VierAIfied: soft line breaks
        if (text.StartsWith('/'))
        {
            var command = text.Split(' ')[0];
            if (Plugin.Commands.AllCommands.TryGetValue(command, out var textCommand))
                Plugin.CommandHelpWindow.UpdateContent(textCommand.Description);
            else if (Plugin.CommandManager.Commands.TryGetValue(command, out var info) && info.ShowInHelp)
                Plugin.CommandHelpWindow.UpdateContent(info.HelpMessage);
        }

        // VierAIfied 1.40.9.27: Up/Down recall is done by the editor (VierAIfied/InputEditor.cs).
        return 0;
    }
}