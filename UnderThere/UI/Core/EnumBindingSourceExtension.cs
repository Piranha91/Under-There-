using System;
using System.Windows.Markup;

namespace UnderThere.UI
{
    /// <summary>
    /// <c>ItemsSource="{Binding Source={ui:EnumBindingSource {x:Type ui:SomeEnum}}}"</c> - fills a
    /// ComboBox with an enum's values without hand-maintaining a parallel list in every view.
    /// </summary>
    public class EnumBindingSourceExtension : MarkupExtension
    {
        public Type? EnumType { get; set; }

        public EnumBindingSourceExtension() { }

        public EnumBindingSourceExtension(Type enumType) => EnumType = enumType;

        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            var type = EnumType;
            if (type == null) throw new InvalidOperationException("EnumBindingSource requires an EnumType.");
            var actual = Nullable.GetUnderlyingType(type) ?? type;
            if (!actual.IsEnum) throw new InvalidOperationException("EnumBindingSource only works on enum types.");
            return Enum.GetValues(actual);
        }
    }
}
