using Microsoft.Extensions.Localization;

namespace ToolboxWeb.Tests;

/// <summary>Answers with the key and its arguments, so a test reads what was said without the words.</summary>
internal class TestTexts : IStringLocalizer
{
    public LocalizedString this[string name] => new(name, name);
    public LocalizedString this[string name, params object[] arguments] => new(name, $"{name}({string.Join(',', arguments)})");
    public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
}

/// <summary>The same, for a service that asks for the texts of a type.</summary>
internal sealed class TestTexts<T> : TestTexts, IStringLocalizer<T>;
