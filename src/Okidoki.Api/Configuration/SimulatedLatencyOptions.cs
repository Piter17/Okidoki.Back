namespace Okidoki.Api.Configuration;

public class SimulatedLatencyOptions : ConfigBase<SimulatedLatencyOptions>, IConfigSection
{
    public static string SectionName => "SimulatedLatency";

    public bool Active {get; init;} = false;

    public int Min { get; init; }
    public int Max { get; init; }
}
