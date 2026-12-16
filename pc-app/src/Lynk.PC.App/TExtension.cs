using System.Windows.Markup;
using Lynk.PC.Core;

namespace Lynk.PC.App;

/// <summary>A text from <see cref="Texts"/> in XAML: {l:T Key}.</summary>
public sealed class TExtension(string key) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => Texts.Get(key);
}
