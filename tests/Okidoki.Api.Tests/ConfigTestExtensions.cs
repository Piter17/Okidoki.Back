using System.Linq.Expressions;
using Microsoft.AspNetCore.Hosting;
using Okidoki.Api.Configuration;

namespace Okidoki.Api.Tests;

internal static class ConfigTestExtensions
{
    // public static IWebHostBuilder UseSetting<TConf, TValue>(
    //     this IWebHostBuilder builder, Expression<Func<TConf, TValue>> selector, TValue? value)
    //     where TConf : ConfigBase<TConf>, IConfigSection
    //     => builder.UseSetting(ConfigBase<TConf>.GetPath(selector), value?.ToString());

    // public static IWebHostBuilder GetSetting<TConf, TValue>(Expression<Func<TConf, TValue >> selector)
        
    //     where TConf : ConfigBase<TConf>, IConfigSection 
}
