using ChatTwo.Util;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Bindings.ImGui;

namespace ChatTwo.Ui.SettingsTabs;

// VierAI-fied (AI generated code): all VierAI settings together in one Settings tab.
public sealed class VierAIConfig : ISettingsTab
{
    private readonly Plugin Plugin;
    private Configuration Mutable { get; }

    public string Name => "VierAI###tabs-vierai";

    public VierAIConfig(Plugin plugin, Configuration mutable)
    {
        Plugin = plugin;
        Mutable = mutable;
    }

    public void Draw(bool changed)
    {
        using (ImRaii.TextWrapPos(0.0f))
        {
            Section("Fade");
            if (ImGuiUtil.OptionCheckbox(ref Mutable.VierAIFade, "Fade the chat window when not in use", "While the mouse is away from the main chat window and you are not typing, the window fades to the unfocused opacities (one for the window itself, one for the message lines). Moving the mouse over it, typing or opening a menu brings it back to the focused look. Pop-out windows are not affected. The focused window opacity stays in the Chat Log tab."))
                CommitLive(c => c.VierAIFade = Mutable.VierAIFade);
            if (Mutable.VierAIFade)
            {
                if (ActiveSlider == null) // not while a value is being dragged or typed
                    Mutable.SanitizeFade();
                using (ImRaii.PushIndent())
                {
                    SliderFloatVertical("Window opacity (unfocused)", "Opacity of the window itself (background, buttons, tabs and input) while it is not in use, as a percentage of the focused look. The background ends up at the focused opacity times this value. The message lines have their own setting below.", ref Mutable.VierAIFadeUnfocusedOpacity, 0f, 100f, 30f, "%.0f%%", commit: v => CommitLive(c => c.VierAIFadeUnfocusedOpacity = v));
                    ImGui.Spacing();

                    SliderFloatVertical("Line opacity (unfocused)", "Opacity of the message lines while the window is not in use. Set it higher than the window opacity to keep the lines more readable while the window itself fades further, or lower to fade the text more. New lines fade down to this level.", ref Mutable.VierAIFadeLineUnfocusedOpacity, 0f, 100f, 30f, "%.0f%%", commit: v => CommitLive(c => c.VierAIFadeLineUnfocusedOpacity = v));
                    ImGui.Spacing();

                    SliderFloatVertical("Fade speed per frame", "How much the opacity changes on each frame while the whole window fades in or out (new lines use the new message fade time instead). The rate is per frame, so it fades faster at higher frame rates: at 2%, going from 100% to 30% takes about 0.6 s at 60 FPS and about 0.25 s at 144 FPS. Lower is smoother and slower.", ref Mutable.VierAIFadeStep, 0.1f, 100f, 2f, "%.1f%% per frame", ImGuiSliderFlags.Logarithmic, v => CommitLive(c => c.VierAIFadeStep = v));
                    ImGui.Spacing();

                    SliderFloatVertical("New message fade time (total)", "While the window is faded, a new line stays at full opacity for the first half of this time, then fades smoothly down to the unfocused line opacity over the second half (the default 20 s is 10 s solid, then 10 s fading). Lines fade one at a time in the order they arrived; lines that scroll out of view first are not shown. 0 turns this off, so new lines follow the other lines.", ref Mutable.VierAIFadeNewLineSeconds, 0f, 120f, 20f, "%.1f s", commit: v => CommitLive(c => c.VierAIFadeNewLineSeconds = v));
                    ImGui.Spacing();
                }

                Section("Line background");
                using (ImRaii.PushIndent())
                {
                    SliderFloatVertical("Bright line background max opacity", "How solid the soft background behind a new line is when it is at its brightest, as a percentage of the strongest it can be. Lower is more see-through; 0 turns the background off. It fades out with the line.", ref Mutable.VierAIFadeLineBgMax, 0f, 100f, 60f, "%.0f%%", commit: v => CommitLive(c => c.VierAIFadeLineBgMax = v));
                    ImGui.Spacing();
                }

                Section("Friends");
                using (ImRaii.PushIndent())
                {
                    if (ImGuiUtil.OptionCheckbox(ref Mutable.VierAIFadeKeepFriends, "Keep friends' messages visible", "Messages from people on your friend list always stay at full opacity, with the bright line background, instead of fading with the other lines. The window itself still fades. Friends are matched by character, so a friend list the game has not loaded yet counts as empty until it has."))
                        CommitLive(c => c.VierAIFadeKeepFriends = Mutable.VierAIFadeKeepFriends);
                    ImGui.Spacing();
                }
            }

            Section("Other");
            ImGuiUtil.OptionCheckbox(ref Mutable.VierAISpellCheck, "Check spelling in the chat input", "Misspelled words are marked. Hover over or right-click one for suggestions, Ignore or Add to dictionary.");
            if (Mutable.VierAISpellCheck)
                VierAIfiedShared.SpellChecker.DrawSettings(); // squiggle style, colour, highlight fill, hover suggestions, ignored words (shared, saved straight away)
            ImGui.Spacing();

            ImGuiUtil.OptionCheckbox(ref Mutable.VierAITellOpensXim, "Send Tell opens XIM", "When XIM is installed and loaded, Send Tell opens that player's XIM conversation instead of typing /tell here.");
            ImGui.Spacing();

            ImGuiUtil.OptionCheckbox(ref Mutable.VierAIInputLimitBar, "Show the message length bar", "A thin bar under the chat input fills up as you type, counting UTF-8 bytes (channel prefix included) against the game's 500-byte limit for one chat line. It starts white, fades to yellow by 375 bytes (75%) and to red by 450 bytes (90%), and stays red past 500. From 400 bytes (80%) the count is shown at its right end. Hover over it for the exact count.");
            ImGui.Spacing();

            ImGuiUtil.OptionCheckbox(ref Mutable.VierAIInputWrap, "Wrap long messages in the input", "The chat input grows to up to 4 rows for a long line instead of scrolling sideways. Enter still sends (it never adds a line break); Up/Down recall earlier messages from the first/last row.");
            ImGui.Spacing();

            ImGuiUtil.OptionCheckbox(ref Mutable.VierAIDragSelect, "Drag to select and copy chat lines", "Drag across lines starting on their text to select them, then Ctrl+C or right-click > Copy selection. A plain click still opens links; dragging empty space still moves the window.");
            ImGui.Spacing();

            ImGuiUtil.OptionCheckbox(ref Mutable.VierAIFoldSpam, "Fold system and glamour spam", "Runs of system, notice and glamour lines are shown as one line you can click to expand.");
            if (Mutable.VierAIFoldSpam)
            {
                using var _ = ImRaii.PushIndent();
                if (ImGuiUtil.InputIntVertical("Shortest run to fold", "How many of those lines in a row before they are folded (2-50).", ref Mutable.VierAIFoldSpamMin))
                    Mutable.VierAIFoldSpamMin = Math.Clamp(Mutable.VierAIFoldSpamMin, 2, 50);
            }
            ImGui.Spacing();
        }
    }

    private static void Section(string title)
    {
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextUnformatted(title);
        ImGui.Spacing();
    }

    // A real slider (track and grab) under its label, full width, with optional help text.
    // Ctrl+click types a value; the result is kept finite and inside the range.
    // Label of the slider that was active (dragged or Ctrl+click typed) on the previous frame, if any.
    internal static string? ActiveSlider;

    // The window opacity and fade settings take effect and are saved as soon as an edit ends
    // (slider released, typed value entered, checkbox clicked), like the window itself, instead of
    // only when Save is pressed.
    internal void CommitLive(Action<Configuration> set)
    {
        set(Plugin.Config);
        Plugin.Config.SanitizeFade();
        Plugin.DeferredSaveFrames = 60;
    }

    internal static bool SliderFloatVertical(string label, string? description, ref float value, float min, float max, float fallback, string format, ImGuiSliderFlags extraFlags = ImGuiSliderFlags.None, Action<float>? commit = null)
    {
        if (!float.IsFinite(value))
            value = fallback;
        // Not while this slider is being edited, so Ctrl+click typing (e.g. 0.15) is not overwritten mid-entry.
        if (ActiveSlider != label)
            value = Math.Clamp(value, min, max);

        ImGui.TextUnformatted(label);
        ImGui.SetNextItemWidth(-1);
        var changed = ImGui.SliderFloat($"##{label}", ref value, min, max, format, ImGuiSliderFlags.AlwaysClamp | extraFlags);
        var committed = ImGui.IsItemDeactivatedAfterEdit();
        // Leave the value alone while the slider is being dragged or typed into (Ctrl+click), so typing is
        // not fought; AlwaysClamp clamps on commit, and the value is checked again on the next frame and by SanitizeFade.
        var active = ImGui.IsItemActive();
        if (active)
            ActiveSlider = label;
        else if (ActiveSlider == label)
            ActiveSlider = null;
        if (description != null)
            ImGuiUtil.HelpText(description);

        if (!active)
        {
            if (!float.IsFinite(value))
                value = fallback;
            value = Math.Clamp(value, min, max);
        }

        if (committed && commit != null)
        {
            if (!float.IsFinite(value))
                value = fallback;
            value = Math.Clamp(value, min, max);
            commit(value);
        }

        return changed;
    }
}
