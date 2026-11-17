using Microsoft.Extensions.Options;
using System.Linq.Expressions;

namespace Okidoki.Api.Extensions;

public static class ConfigExtensions
{
    extension(IServiceCollection services)
    {
        public OptionsBuilder<T> BindConfig<T>(string sectionName) where T : class
            => services
                .AddOptions<T>()
                .BindConfiguration(sectionName);

        public OptionsBuilder<T> BindConfig<T>() where T : class, IConfigSection
            => services
                .BindConfig<T>(T.SectionName);
    }

    extension(IConfiguration config)
    {
        public T? GetSetction<T>() where T : class, IConfigSection 
            => config.GetSection(T.SectionName).Get<T>();

        public bool HasSection<T>() where T : class, IConfigSection 
            => config.GetSection(T.SectionName).Exists();

        public TValue? GetValue<TConf, TValue>(Expression<Func<TConf, TValue >> selector) 
            where TConf : ConfigBase<TConf>, IConfigSection
            => config.GetValue<TValue>(ConfigBase<TConf>.GetPath(selector));

        public void SetValue<TConf, TValue>(Expression<Func<TConf, TValue >> selector, TValue? value) 
            where TConf : ConfigBase<TConf>, IConfigSection
            => config[ConfigBase<TConf>.GetPath(selector)] = value?.ToString();
    }
}
