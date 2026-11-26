using Microsoft.Extensions.Configuration;
using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using System.Reflection;

namespace Okidoki.App.Configuration;

public interface IConfigSection
{
    static abstract string SectionName { get; }
    IEnumerable<ValidationResult> Validate(IConfiguration configuration) => [];
}

public abstract class ConfigBase<TSelf>
    where TSelf : ConfigBase<TSelf>, IConfigSection
{
    public static string GetPath<TValue>(Expression<Func<TSelf, TValue>> selector)
    {
        ArgumentNullException.ThrowIfNull(selector);

        Expression body = selector.Body;
        while (body is UnaryExpression
               {
                   NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked
               } conversion)
        {
            body = conversion.Operand;
        }

        if (body is not MemberExpression
            {
                Member: PropertyInfo property,
                Expression: ParameterExpression parameter
            }
            || parameter != selector.Parameters[0])
        {
            throw new ArgumentException(
                "Selector must select a property directly on the configuration type.",
                nameof(selector));
        }

        return $"{TSelf.SectionName}:{property.Name}";
    }
}