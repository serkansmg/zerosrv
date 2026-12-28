namespace SMG.BlazorComponents.Forms;

/// <summary>
/// An option for <see cref="SmgSelect{TValue}"/> and <see cref="SmgPills{TValue}"/>:
/// a display string paired with its underlying value.
/// </summary>
/// <typeparam name="TValue">The value type carried by the option.</typeparam>
/// <param name="Value">The underlying value.</param>
/// <param name="Text">Primary display text (also shown on the trigger when selected).</param>
/// <param name="Group">Optional filter group (e.g. "kadın"/"erkek") matched by SmgSelect filter tabs.</param>
/// <param name="Sub">Optional muted sub-text shown under the primary text in the list.</param>
/// <param name="Icon">Optional leading SmgIcon name shown before the text.</param>
/// <param name="Tooltip">Optional hover text for the list item (e.g. the full text when <paramref name="Text"/> is shortened).</param>
public sealed record SmgSelectOption<TValue>(TValue Value, string Text, string? Group = null, string? Sub = null, string? Icon = null,
    string? Tooltip = null);
