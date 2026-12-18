// VierAI-fied 1.41.2.15 (AI generated code): compact Quick Symbols button beside the chat input.
// Shown only when QuickSymbols (QuickSymbolsVierAIfied or QuickSymbols) is installed, loaded, and exposes OpenPicker.
using ChatTwo.Code;
using ChatTwo.Ui.Handler;
using ChatTwo.Util;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;

namespace ChatTwo.VierAIfied;

internal static class QuickSymbolsButton
{
    private static readonly string IconText = FontAwesomeIcon.Icons.ToIconString();
    private static readonly string ButtonLabel = $"{IconText}##chat2-qs-button";

    /// <summary>Width (button + preceding SameLine spacing) to subtract from inputWidth, or 0 when hidden.</summary>
    internal static float ReserveWidth(Plugin plugin)
    {
        if (!QuickSymbolsBridge.IsOpenPickerAvailable())
            return 0f;

        using (plugin.FontManager.FontAwesome.Push())
            return ImGui.CalcTextSize(IconText).X + ImGui.GetStyle().FramePadding.X * 2f + ImGui.GetStyle().ItemSpacing.X;
    }

    /// <summary>Draws the Quick Symbols button right after the chat input when visible.</summary>
    internal static void Draw(InputHandler h, Tab activeTab, bool visible)
    {
        if (!visible)
            return;

        var enabled = activeTab is { InputDisabled: false };
        ImGui.SameLine();

        bool clicked;
        bool activated;
        bool deactivated;
        using (ImRaii.Disabled(!enabled))
        using (h.Plugin.FontManager.FontAwesome.Push())
        {
            clicked = ImGui.Button(ButtonLabel);
            activated = ImGui.IsItemActivated();
            deactivated = ImGui.IsItemDeactivated();
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGuiUtil.Tooltip("Quick Symbols");

        if (!enabled)
            return;

        if (activated)
            QuickSymbolsBridge.OnButtonPressed(h, activeTab);

        if (clicked)
            QuickSymbolsBridge.OpenPicker(h, activeTab);
        else if (deactivated)
            QuickSymbolsBridge.OnButtonCancelled(h);
    }
}
