using System.Text.Json;
using System.Text.Json.Serialization;
using Okidoki.Api.Json;

namespace Okidoki.Api.Tests.Tests.Contract.Serialization;

public sealed class JsonEnumSerializationTests
{
    [Fact]
    public void FlagsEnumsAreNumbersAndOtherEnumsAreStrings()
    {
        var options = new JsonSerializerOptions();
        options.Converters.Add(new FlagsToLongConverter());
        options.Converters.Add(new JsonStringEnumConverter());

        JsonSerializer.Serialize(TestPermissions.Read | TestPermissions.Write, options)
            .Should().Be("3");
        JsonSerializer.Serialize(TestState.Ready, options)
            .Should().Be("\"Ready\"");
        JsonSerializer.Deserialize<TestPermissions>("3", options)
            .Should().Be(TestPermissions.Read | TestPermissions.Write);
    }

    [Theory]
    [InlineData("\"Read\"")]
    [InlineData("true")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("null")]
    public void FlagsEnumsRejectNonNumericTokens(string json)
    {
        var options = new JsonSerializerOptions();
        options.Converters.Add(new FlagsToLongConverter());

        var signed = () => JsonSerializer.Deserialize<TestPermissions>(json, options);
        var unsigned = () => JsonSerializer.Deserialize<UnsignedPermissions>(json, options);
        signed.Should().Throw<JsonException>();
        unsigned.Should().Throw<JsonException>();
    }

    [Flags]
    private enum TestPermissions
    {
        Read = 1,
        Write = 2,
    }

    private enum TestState
    {
        Ready,
    }

    [Flags]
    private enum UnsignedPermissions : ulong
    {
        Read = 1,
    }
}
