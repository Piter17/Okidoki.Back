namespace Okidoki.Api.Configuration;

public class SimulatedLatencyOptions : ConfigBase<SimulatedLatencyOptions>, IConfigSection
{
    public static string SectionName => "SimulatedLatency";

    public int Min { get; init; }
    public int Max { get; init; }
}
