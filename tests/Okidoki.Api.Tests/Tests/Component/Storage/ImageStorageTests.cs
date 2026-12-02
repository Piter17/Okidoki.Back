using System.Net;
using System.Text.Json;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Azure.Core.Pipeline;
using Azure.Storage.Blobs;
using IdGen;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Okidoki.Api.Configuration;
using Okidoki.Api.Extensions;
using Okidoki.Api.Initialization;
using Okidoki.Api.Json;
using Okidoki.App.Configuration;
using Okidoki.App.Contracts;
using Okidoki.App.Interfaces.Services;
using Okidoki.Infrastructure.Storage;

namespace Okidoki.Api.Tests.Tests.Component.Storage;

public sealed class ImageStorageTests
{
    private static readonly Uri Endpoint = new(
        "https://0123456789abcdef0123456789abcdef.r2.cloudflarestorage.com/"
    );
    private const string Bucket = "images";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task R2UploadsAndDeletesTheSameObject(bool nonSeekable)
    {
        using var client = new RecordingS3Client();
        var storage = CreateStorage(client);
        using var bytes = new MemoryStream([1, 2, 3]);
        using Stream content = nonSeekable ? new NonSeekableStream(bytes) : bytes;
        var token = TestContext.Current.CancellationToken;

        var result = await storage.UploadGuildImageAsync(
            42,
            content,
            "image.PNG",
            "image/png",
            token
        );

        result.Success.Should().BeTrue();
        result.ResourceUri.Should().NotBeNull();
        result.ResourceUri!.AbsolutePath.Should().StartWith("/images/guild-content/42/");
        result.ResourceUri.AbsolutePath.Should().EndWith(".png");
        client.UploadedData.Should().Equal(1, 2, 3);
        client.UploadRequest!.ContentType.Should().Be("image/png");
        client.UploadRequest.AutoCloseStream.Should().BeFalse();
        client.UploadRequest.AutoResetStreamPosition.Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://cdn.example.com/")]
    public async Task R2SignsStoredUrlAndRejectsOtherEndpointsAndInvalidLifetimes(
        string? cdnEndpoint
    )
    {
        using var client = new RecordingS3Client();
        var storage = CreateStorage(client, cdnEndpoint);
        using var content = new MemoryStream([1]);
        var result = await storage.UploadUserAvatarAsync(
            7,
            content,
            "avatar.png",
            "image/png",
            TestContext.Current.CancellationToken
        );

        var signed = storage.GetReadUri(result.ResourceUri!.ToString(), TimeSpan.FromDays(7));
        signed.Host.Should().Be(Endpoint.Host);
        signed.AbsolutePath.Should().Be(result.ResourceUri.AbsolutePath);
        signed.Query.Should().Contain("X-Amz-Expires=604800").And.Contain("X-Amz-Signature=");
        signed.Query.Should().Contain("%2Fauto%2Fs3%2F");
        signed.ToString().Should().NotContain("secret-key");

        var foreignUrl = "https://example.com/images/user-data/7/avatar.png";
        var signingForeignUrl = () => storage.GetReadUri(foreignUrl, TimeSpan.FromDays(1));
        signingForeignUrl.Should().Throw<ArgumentException>();
        await storage
            .Invoking(x => x.DeleteAsync(foreignUrl, TestContext.Current.CancellationToken))
            .Should()
            .ThrowAsync<ArgumentException>();
        var excessiveLifetime = () =>
            storage.GetReadUri(result.ResourceUri.ToString(), TimeSpan.FromDays(8));
        excessiveLifetime.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public async Task R2SdkSendsTheStreamWithoutChunkedSigning()
    {
        var handler = new RecordingHttpHandler();
        using var client = new AmazonS3Client(
            new BasicAWSCredentials("access-key", "secret-key"),
            new AmazonS3Config
            {
                ServiceURL = Endpoint.ToString(),
                AuthenticationRegion = "auto",
                ForcePathStyle = true,
                HttpClientFactory = new TestHttpClientFactory(handler),
            }
        );
        var storage = CreateStorage(client);
        using var content = new MemoryStream([0, 1, 2, 3]);
        content.Position = 1;

        var result = await storage.UploadUserAvatarAsync(
            7,
            content,
            "avatar.png",
            "image/png",
            TestContext.Current.CancellationToken
        );

        result.Success.Should().BeTrue();
        handler.Method.Should().Be(HttpMethod.Put);
        handler.Path.Should().Be(result.ResourceUri!.AbsolutePath);
        handler.Body.Should().Equal(1, 2, 3);
        handler.ContentType.Should().Be("image/png");
        handler.PayloadHash.Should().Be("UNSIGNED-PAYLOAD");
        handler.ContentEncoding.Should().NotContain("aws-chunked");
    }

    [Theory]
    [InlineData(null, 604800)]
    [InlineData(3600, 3600)]
    public void HttpAndSignalRSerializationUseConfiguredR2Lifetime(int? configured, int expected)
    {
        using var client = new RecordingS3Client();
        var storage = CreateStorage(client);
        var setup = new JsonOptionsSetup(
            storage,
            Options.Create(new ImageStorageOptions { Provider = ImageStorageProvider.R2 }),
            Options.Create(new AppOptions { ImageReadUrlLifetimeSeconds = configured })
        );
        var http = new Microsoft.AspNetCore.Http.Json.JsonOptions();
        var mvc = new Microsoft.AspNetCore.Mvc.JsonOptions();
        var signalR = new JsonHubProtocolOptions();
        setup.Configure(http);
        setup.Configure(mvc);
        setup.Configure(signalR);
        var profile = new UserProfileDto
        {
            Id = 7,
            UserName = "test",
            ProfilePicture = $"{Endpoint}{Bucket}/user-data/7/avatar.png",
        };

        foreach (
            var json in new[]
            {
                JsonSerializer.Serialize(profile, http.SerializerOptions),
                JsonSerializer.Serialize(profile, mvc.JsonSerializerOptions),
                JsonSerializer.Serialize(profile, signalR.PayloadSerializerOptions),
            }
        )
        {
            using var document = JsonDocument.Parse(json);
            var url = new Uri(document.RootElement.GetProperty("profilePicture").GetString()!);
            var expiry = int.Parse(QueryHelpers.ParseQuery(url.Query)["X-Amz-Expires"].ToString());
            expiry.Should().BeInRange(expected - 10, expected);
        }
    }

    [Fact]
    public async Task R2SurfacesUploadErrorsAndCancellation()
    {
        using var client = new RecordingS3Client
        {
            Failure = new InvalidOperationException("upload failed"),
        };
        var storage = CreateStorage(client);
        using var content = new MemoryStream([1]);
        var result = await storage.UploadUserAvatarAsync(
            7,
            content,
            "avatar.png",
            "image/png",
            TestContext.Current.CancellationToken
        );
        result.Success.Should().BeFalse();
        result.Error.Should().BeSameAs(client.Failure);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        client.Failure = new OperationCanceledException(cancellation.Token);
        await storage
            .Invoking(x =>
                x.UploadUserAvatarAsync(7, content, "avatar.png", "image/png", cancellation.Token)
            )
            .Should()
            .ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task AzureDeletesResourceUrlIncludingAzuriteAccountPath()
    {
        var handler = new AzureDeleteHandler();
        var options = new BlobClientOptions
        {
            Transport = new HttpClientTransport(new HttpClient(handler)),
        };
        var client = new BlobServiceClient("UseDevelopmentStorage=true", options);
        var storage = new AzureBlobImageStorageService(
            client,
            new IdGenerator(1),
            NullLogger<AzureBlobImageStorageService>.Instance
        );

        await storage.DeleteAsync(
            "http://127.0.0.1:10000/devstoreaccount1/guild-content/42/image.png",
            TestContext.Current.CancellationToken
        );

        handler.Path.Should().Be("/devstoreaccount1/guild-content/42/image.png");
        handler.Method.Should().Be(HttpMethod.Delete);
    }

    [Fact]
    public void ConfigurationSelectsR2WithoutAzureCredentialsAndRejectsInvalidLifetime()
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:AppDb"] =
                "Server=localhost;Database=Test;User Id=test;Password=test;TrustServerCertificate=True",
        };
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        config.SetValue((ImageStorageOptions x) => x.Provider, ImageStorageProvider.R2);
        config.SetValue((R2StorageOptions x) => x.AccountId, "0123456789abcdef0123456789abcdef");
        config.SetValue((R2StorageOptions x) => x.BucketName, Bucket);
        config.SetValue((R2StorageOptions x) => x.AccessKeyId, "access-key");
        config.SetValue((R2StorageOptions x) => x.SecretAccessKey, "secret-key");
        config.SetValue((R2StorageOptions x) => x.CdnEndpoint, "https://cdn.example.com/");
        config.SetValue((AppOptions x) => x.ImageReadUrlLifetimeSeconds, 3600);
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton<IConfiguration>(config);
        services.AddApplicationServices(config);
        services.ConfigureOptions<JsonOptionsSetup>();
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IAmazonS3>().Config.ServiceURL.Should().Be(Endpoint.ToString());
        provider
            .GetRequiredService<IImageStorageService>()
            .Should()
            .BeOfType<R2ImageStorageService>();
        provider
            .GetRequiredService<IImageStorageSecureService>()
            .Should()
            .BeSameAs(provider.GetRequiredService<IImageStorageService>());
        provider
            .GetRequiredService<IOptions<AppOptions>>()
            .Value.ImageReadUrlLifetimeSeconds.Should()
            .Be(3600);
        var jsonOptions = provider
            .GetRequiredService<IOptions<Microsoft.AspNetCore.Mvc.JsonOptions>>()
            .Value;
        var profile = new UserProfileDto
        {
            Id = 7,
            UserName = "test",
            ProfilePicture = $"{Endpoint}{Bucket}/user-data/7/avatar.png",
        };
        JsonSerializer
            .Serialize(profile, jsonOptions.JsonSerializerOptions)
            .Should()
            .Contain("X-Amz-Expires=3600");

        config.SetValue((AppOptions x) => x.ImageReadUrlLifetimeSeconds, 604801);
        var invalidServices = new ServiceCollection().AddLogging();
        invalidServices.AddSingleton<IConfiguration>(config);
        invalidServices.AddApplicationServices(config);
        using var invalidProvider = invalidServices.BuildServiceProvider();
        var invalid = () => invalidProvider.GetRequiredService<IOptions<AppOptions>>().Value;
        invalid
            .Should()
            .Throw<OptionsValidationException>()
            .WithMessage("*ImageReadUrlLifetimeSeconds*");
    }

    [Fact]
    public void ConfigurationDefaultsToAzure()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:AppDb"] =
                        "Server=localhost;Database=Test;User Id=test;Password=test;TrustServerCertificate=True",
                    ["ConnectionStrings:BlobStorage"] = "UseDevelopmentStorage=true",
                }
            )
            .Build();
        var services = new ServiceCollection().AddLogging();
        services.AddSingleton<IConfiguration>(config);
        services.AddApplicationServices(config);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        scope
            .ServiceProvider.GetRequiredService<IImageStorageService>()
            .Should()
            .BeOfType<AzureBlobImageStorageService>();
        provider
            .GetRequiredService<IImageStorageSecureService>()
            .Should()
            .BeOfType<ImageStorageSecureService>();
        provider
            .GetRequiredService<IOptions<AppOptions>>()
            .Value.GetImageReadLifetime(ImageStorageProvider.Azure)
            .Should()
            .Be(TimeSpan.FromDays(90));
    }

    [Theory]
    [InlineData("Unknown")]
    [InlineData("99")]
    public void ConfigurationRejectsInvalidStorageProviders(string value)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:AppDb"] =
                        "Server=localhost;Database=Test;User Id=test;Password=test;TrustServerCertificate=True",
                    [ImageStorageOptions.GetPath(x => x.Provider)] = value,
                }
            )
            .Build();

        var configure = () => new ServiceCollection().AddApplicationServices(config);
        configure.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void TypedWebHostSettingsPreserveConfigurationPathsAndValues()
    {
        var builder = WebApplication.CreateBuilder().WebHost;
        builder.UseSetting((ImageStorageOptions x) => x.Provider, ImageStorageProvider.R2);
        builder.UseSetting((AppOptions x) => x.ImageReadUrlLifetimeSeconds, 3600);

        builder
            .GetSetting((ImageStorageOptions x) => x.Provider)
            .Should()
            .Be(ImageStorageProvider.R2.ToString());
        builder
            .GetSetting((AppOptions x) => x.ImageReadUrlLifetimeSeconds)
            .Should()
            .Be(3600.ToString());
    }

    [Theory]
    [InlineData(ImageStorageProvider.Azure, null, 7776000)]
    [InlineData(ImageStorageProvider.R2, null, 604800)]
    [InlineData(ImageStorageProvider.Azure, 3600, 3600)]
    [InlineData(ImageStorageProvider.R2, 3600, 3600)]
    public void ReadLifetimeUsesAppConfigurationAndProviderDefault(
        ImageStorageProvider provider,
        int? configured,
        int expected
    )
    {
        var options = new AppOptions { ImageReadUrlLifetimeSeconds = configured };
        options.GetImageReadLifetime(provider).Should().Be(TimeSpan.FromSeconds(expected));
    }

    [Theory]
    [InlineData(ImageStorageProvider.Azure, 0)]
    [InlineData(ImageStorageProvider.R2, 0)]
    [InlineData(ImageStorageProvider.R2, 604801)]
    public async Task InvalidReadLifetimeIsRejectedAtStartup(
        ImageStorageProvider provider,
        int seconds
    )
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:AppDb"] =
                        "Server=localhost;Database=Test;User Id=test;Password=test;TrustServerCertificate=True",
                    ["ConnectionStrings:BlobStorage"] = "UseDevelopmentStorage=true",
                }
            )
            .Build();
        config.SetValue((ImageStorageOptions x) => x.Provider, provider);
        config.SetValue((AppOptions x) => x.ImageReadUrlLifetimeSeconds, seconds);
        if (provider == ImageStorageProvider.R2)
        {
            config.SetValue(
                (R2StorageOptions x) => x.AccountId,
                "0123456789abcdef0123456789abcdef"
            );
            config.SetValue((R2StorageOptions x) => x.BucketName, Bucket);
            config.SetValue((R2StorageOptions x) => x.AccessKeyId, "access-key");
            config.SetValue((R2StorageOptions x) => x.SecretAccessKey, "secret-key");
        }

        using var host = CreateValidationHost(config);
        await host.Invoking(x => x.StartAsync(TestContext.Current.CancellationToken))
            .Should()
            .ThrowAsync<OptionsValidationException>()
            .WithMessage("*ImageReadUrlLifetimeSeconds*");
    }

    [Fact]
    public async Task PreviousR2LifetimeSettingIsNotSilentlyIgnored()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:AppDb"] =
                        "Server=localhost;Database=Test;User Id=test;Password=test;TrustServerCertificate=True",
                    ["ImageStorage:R2:ReadUrlLifetimeSeconds"] = "3600",
                }
            )
            .Build();
        config.SetValue((ImageStorageOptions x) => x.Provider, ImageStorageProvider.R2);

        using var host = CreateValidationHost(config);
        await host.Invoking(x => x.StartAsync(TestContext.Current.CancellationToken))
            .Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage("*ReadUrlLifetimeSeconds*");
    }

    [Theory]
    [InlineData("AccountId", null)]
    [InlineData("AccountId", "not-an-account")]
    [InlineData("BucketName", "bad..name")]
    [InlineData("AccessKeyId", " ")]
    [InlineData("SecretAccessKey", null)]
    public async Task InvalidR2SettingsFailAtHostStartup(string property, string? value)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:AppDb"] =
                "Server=localhost;Database=Test;User Id=test;Password=test;TrustServerCertificate=True",
            ["ImageStorage:Provider"] = "R2",
            ["ImageStorage:R2:AccountId"] = "0123456789abcdef0123456789abcdef",
            ["ImageStorage:R2:BucketName"] = Bucket,
            ["ImageStorage:R2:AccessKeyId"] = "access-key",
            ["ImageStorage:R2:SecretAccessKey"] = "secret-key",
        };
        settings[$"ImageStorage:R2:{property}"] = value;
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        using var host = CreateValidationHost(config);

        var resolveClient = () => host.Services.GetRequiredService<IAmazonS3>();
        resolveClient.Should().Throw<OptionsValidationException>().WithMessage($"*{property}*");
        await host.Invoking(x => x.StartAsync(TestContext.Current.CancellationToken))
            .Should()
            .ThrowAsync<OptionsValidationException>()
            .WithMessage($"*{property}*");
    }

    [Fact]
    public async Task MissingAppConfigUsesAzureDefaultsAtHostStartup()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:AppDb"] =
                        "Server=localhost;Database=Test;User Id=test;Password=test;TrustServerCertificate=True",
                    ["ConnectionStrings:BlobStorage"] = "UseDevelopmentStorage=true",
                }
            )
            .Build();
        using var host = CreateValidationHost(config);
        await host.StartAsync(TestContext.Current.CancellationToken);
        host.Services.GetRequiredService<IOptions<AppOptions>>()
            .Value.GetImageReadLifetime(ImageStorageProvider.Azure)
            .Should()
            .Be(TimeSpan.FromDays(90));
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task R2OptionsAreValidatedOnStartupWithoutConnectingToR2()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:AppDb"] =
                        "Server=localhost;Database=Test;User Id=test;Password=test;TrustServerCertificate=True",
                    ["ImageStorage:Provider"] = "R2",
                    ["ImageStorage:R2:AccountId"] = "0123456789abcdef0123456789abcdef",
                    ["ImageStorage:R2:BucketName"] = Bucket,
                    ["ImageStorage:R2:AccessKeyId"] = "access-key",
                    ["ImageStorage:R2:SecretAccessKey"] = "secret-key",
                    ["AppConfig:ImageReadUrlLifetimeSeconds"] = "604800",
                }
            )
            .Build();
        using var host = CreateValidationHost(config);

        await host.StartAsync(TestContext.Current.CancellationToken);
        host.Services.GetRequiredService<IImageStorageService>()
            .Should()
            .BeOfType<R2ImageStorageService>();
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(false, true, "redis://localhost:6379", "prefix", "Enabled")]
    [InlineData(true, false, null, "prefix", "ConnectionStrings:Redis")]
    [InlineData(true, false, "localhost:6379", " ", "KeyPrefix")]
    public async Task InvalidRedisSettingsFailAtHostStartup(
        bool enabled,
        bool authorizationEnabled,
        string? connection,
        string? prefix,
        string expected
    )
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:AppDb"] =
                        "Server=localhost;Database=Test;User Id=test;Password=test;TrustServerCertificate=True",
                    ["ConnectionStrings:BlobStorage"] = "UseDevelopmentStorage=true",
                    ["ConnectionStrings:Redis"] = connection,
                }
            )
            .Build();
        config.SetValue((GuildAuthorizationRedis x) => x.Enabled, enabled);
        config.SetValue(
            (GuildAuthorizationRedis x) => x.AuthorizationEnabled,
            authorizationEnabled
        );
        config.SetValue((GuildAuthorizationRedis x) => x.KeyPrefix, prefix);

        using var host = CreateValidationHost(config);
        await host.Invoking(x => x.StartAsync(TestContext.Current.CancellationToken))
            .Should()
            .ThrowAsync<OptionsValidationException>()
            .WithMessage($"*{expected}*");
    }

    private static IHost CreateValidationHost(IConfiguration config)
    {
        config["Audit:Environment"] ??= "test";
        config["Audit:Region"] ??= "local";
        return new HostBuilder()
            .ConfigureServices(services =>
            {
                services.AddSingleton(config);
                services.AddApplicationServices(config);
                services.RemoveAll<IHostedService>();
            })
            .Build();
    }

    private static R2ImageStorageService CreateStorage(
        IAmazonS3 client,
        string? cdnEndpoint = null
    ) =>
        new(
            client,
            Options.Create(
                new R2StorageOptions
                {
                    AccountId = "0123456789abcdef0123456789abcdef",
                    BucketName = Bucket,
                    CdnEndpoint = cdnEndpoint,
                }
            ),
            new IdGenerator(1),
            NullLogger<R2ImageStorageService>.Instance
        );

    private sealed class RecordingS3Client : AmazonS3Client
    {
        public RecordingS3Client()
            : base(
                new BasicAWSCredentials("access-key", "secret-key"),
                new AmazonS3Config
                {
                    ServiceURL = Endpoint.ToString(),
                    AuthenticationRegion = "auto",
                    ForcePathStyle = true,
                }
            ) { }

        public PutObjectRequest? UploadRequest { get; private set; }
        public DeleteObjectRequest? DeleteRequest { get; private set; }
        public byte[]? UploadedData { get; private set; }
        public Exception? Failure { get; set; }

        public override async Task<PutObjectResponse> PutObjectAsync(
            PutObjectRequest request,
            CancellationToken cancellationToken = default
        )
        {
            if (Failure is not null)
                throw Failure;
            UploadRequest = request;
            using var buffer = new MemoryStream();
            await request.InputStream.CopyToAsync(buffer, cancellationToken);
            UploadedData = buffer.ToArray();
            return new PutObjectResponse();
        }

        public override Task<DeleteObjectResponse> DeleteObjectAsync(
            DeleteObjectRequest request,
            CancellationToken cancellationToken = default
        )
        {
            DeleteRequest = request;
            return Task.FromResult(new DeleteObjectResponse());
        }
    }

    private sealed class NonSeekableStream(Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count) =>
            inner.Read(buffer, offset, count);

        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default
        ) => inner.ReadAsync(buffer, cancellationToken);

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
    }

    private sealed class TestHttpClientFactory(HttpMessageHandler handler)
        : Amazon.Runtime.HttpClientFactory
    {
        public override HttpClient CreateHttpClient(IClientConfig clientConfig) =>
            new(handler, disposeHandler: false);

        public override bool UseSDKHttpClientCaching(IClientConfig clientConfig) => false;
    }

    private sealed class RecordingHttpHandler : HttpMessageHandler
    {
        public HttpMethod? Method { get; private set; }
        public string? Path { get; private set; }
        public byte[]? Body { get; private set; }
        public string? ContentType { get; private set; }
        public string? PayloadHash { get; private set; }
        public string[] ContentEncoding { get; private set; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            Method = request.Method;
            Path = request.RequestUri!.AbsolutePath;
            Body = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
            ContentType = request.Content.Headers.ContentType?.MediaType;
            PayloadHash = request.Headers.GetValues("x-amz-content-sha256").Single();
            ContentEncoding = request.Content.Headers.ContentEncoding.ToArray();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("") };
        }
    }

    private sealed class AzureDeleteHandler : HttpMessageHandler
    {
        public HttpMethod? Method { get; private set; }
        public string? Path { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            Method = request.Method;
            Path = request.RequestUri!.AbsolutePath;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted));
        }
    }
}

