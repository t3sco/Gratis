using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Linq.Expressions;
using Gratis.Data;
using Gratis.Rendering;

namespace Gratis.Windows;

public sealed record SettingsPresetChoice(string Label, Dictionary<string, object> Values, string? Tip = null);

public sealed record SettingsPresetDefinition(string Id, string Section, string Group, string Label, string Tip,
    SettingsPresetChoice[] Choices, string[]? Keep = null);

public sealed class SettingsPreset {
    public const float Tolerance = .0005f;
    public const int Custom = -1;
    private readonly (SettingsEntry Entry, object Value)[][] writes;
    private readonly Func<SystemConfig, bool>[] matchers;
    private readonly string[] searchable;

    public string Id { get; }
    public string Section { get; }
    public string Group { get; }
    public string Label { get; }
    public string Tooltip { get; }
    public string[] ChoiceLabels { get; }
    public string?[] ChoiceTips { get; }
    public SettingsEntry[] Covered { get; }

    private SettingsPreset(SettingsPresetDefinition definition, SettingsEntry[] covered,
        (SettingsEntry, object)[][] writes, Func<SystemConfig, bool>[] matchers) {
        Id = definition.Id;
        Section = definition.Section;
        Group = definition.Group;
        Label = definition.Label;
        Tooltip = definition.Tip;
        ChoiceLabels = definition.Choices.Select(c => c.Label).ToArray();
        ChoiceTips = definition.Choices.Select(c => c.Tip).ToArray();
        Covered = covered;
        this.writes = writes;
        this.matchers = matchers;
        searchable = [Label, .. ChoiceLabels, .. ChoiceTips.OfType<string>(), .. covered.Select(SettingsLayout.RowLabel)];
    }

    public int ChoiceCount => matchers.Length;

    public Vector4 ChoiceColor(int choice) =>
        MarkerColors.IsCustomPath(Id) ? (Vector4)writes[choice][0].Value : GratisTheme.WarmAccent;

    public int Current(SystemConfig config) {
        for (var i = 0; i < matchers.Length; i++)
            if (matchers[i](config))
                return i;
        return Custom;
    }

    public int Matching(SystemConfig config) {
        var count = 0;
        foreach (var matcher in matchers)
            count += matcher(config) ? 1 : 0;
        return count;
    }

    public void Apply(SystemConfig config, int choice) {
        foreach (var (entry, value) in writes[choice])
            entry.Set(config, value);
    }

    public bool Matches(string search) => string.IsNullOrWhiteSpace(search)
        || search.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word =>
            searchable.Any(text => text.Contains(word, StringComparison.OrdinalIgnoreCase))
            || SettingsLayout.GroupLabel(Group).Contains(word, StringComparison.OrdinalIgnoreCase)
            || SettingsLayout.SectionLabel(Section).Contains(word, StringComparison.OrdinalIgnoreCase));

    internal static SettingsPreset[] CreateAll(IEnumerable<SettingsPresetDefinition> definitions,
        IReadOnlyCollection<SettingsEntry> entries) => definitions.Select(d => Create(d, entries)).ToArray();

    internal static SettingsPreset Create(SettingsPresetDefinition definition, IReadOnlyCollection<SettingsEntry> entries) {
        if (definition.Choices.Length == 0)
            throw new InvalidOperationException($"Preset {definition.Id} has no choices.");
        var covered = new List<SettingsEntry>();
        var writes = new (SettingsEntry, object)[definition.Choices.Length][];
        var matchers = new Func<SystemConfig, bool>[definition.Choices.Length];
        for (var i = 0; i < definition.Choices.Length; i++) {
            var choice = definition.Choices[i];
            if (choice.Values.Count == 0)
                throw new InvalidOperationException($"Preset {definition.Id} choice {choice.Label} sets nothing.");
            var parameter = Expression.Parameter(typeof(SystemConfig), "config");
            Expression? all = null;
            var choiceWrites = new List<(SettingsEntry, object)>();
            foreach (var (path, value) in choice.Values) {
                var entry = entries.FirstOrDefault(e => e.Path == path)
                    ?? throw new InvalidOperationException($"Preset {definition.Id} names an unknown setting: {path}");
                var member = entry.FieldAccess(parameter);
                if (value.GetType() != member.Type)
                    throw new InvalidOperationException(
                        $"Preset {definition.Id} sets {path} to a {value.GetType().Name}, but it is a {member.Type.Name}.");
                Expression same = member.Type == typeof(float)
                    ? Expression.LessThan(Expression.Call(typeof(MathF).GetMethod(nameof(MathF.Abs), [typeof(float)])!,
                        Expression.Subtract(member, Expression.Constant(value))), Expression.Constant(Tolerance))
                    : Expression.Equal(member, Expression.Constant(value, member.Type));
                all = all is null ? same : Expression.AndAlso(all, same);
                choiceWrites.Add((entry, value));
                if (!covered.Contains(entry))
                    covered.Add(entry);
            }
            writes[i] = choiceWrites.ToArray();
            matchers[i] = Expression.Lambda<Func<SystemConfig, bool>>(all!, parameter).Compile();
        }
        foreach (var path in definition.Keep ?? [])
            if (!covered.Any(e => e.Path == path))
                throw new InvalidOperationException($"Preset {definition.Id} keeps a setting it never sets: {path}");
        return new(definition, covered.ToArray(), writes, matchers);
    }
}
