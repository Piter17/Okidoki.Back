using Microsoft.Extensions.Options;

namespace Okidoki.Api.Middlewares;

public class SimulatedLatencyMiddleware(
    RequestDelegate next,
    IOptionsMonitor<SimulatedLatencyOptions> options)
{
    private readonly ThreadLocal<Random> _random = new();

    public async Task Invoke(HttpContext context)
    {
        var conf = options.CurrentValue;

        if(conf.Active)
        {
            int delayInMs = _random.Value?.Next(
                conf.Min,
                conf.Max
            ) ?? 0;

            await Task.Delay(delayInMs);            
        }
        
        await next(context);
    }
}

public static class SimulatedLatencyExtensions
{
    public static IApplicationBuilder UseSimulatedLatency(
        this IApplicationBuilder app,
        IConfiguration configuration
    )
    {
        return configuration.HasSection<SimulatedLatencyOptions>()
            ? app.UseMiddleware<SimulatedLatencyMiddleware>()
            : app;
    }
}