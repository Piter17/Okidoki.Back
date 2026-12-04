using System.Reflection;
using IdGen.DependencyInjection;
using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Events;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Queries;
using LiteBus.Queries.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Okidoki.App.Contracts;
using Okidoki.App.Infrastructure.Commands.Channel;
using Okidoki.App.Infrastructure.Commands.Guild;
using Okidoki.App.Infrastructure.Commands.UserProfile;
using Okidoki.App.Infrastructure.Queries.Guild;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.App.Services;
using Okidoki.Domain.Authorization;
using Okidoki.Domain.Entities;
using Okidoki.Infrastructure.RealTime;

namespace Okidoki.Api.Tests.Tests.Unit.Guilds;

public sealed class GuildCommandPipelineTests
{
    [Fact]
    public async Task InvalidGuildCommandsAreRejectedBeforeHandlers()
    {
        await using var fixture = await PipelineFixture.CreateAsync();
        var token = TestContext.Current.CancellationToken;
        using var emptyImage = new MemoryStream();

        var invalidGuild = await fixture
            .Mediator.Invoking(x =>
                x.SendAsync(
                    new CreateGuildCommand(" ", emptyImage, "image.png", "image/png"),
                    token
                )
            )
            .Should()
            .ThrowAsync<LiteBusMessageInvalidException>();
        invalidGuild.Which.Failures.Select(x => x.Member).Should().BeEquivalentTo("Name", "Image");

        fixture.Authorization.Data = new GuildAuthorizationData(1, true, GuildPermissions.Admin);
        foreach (var name in new[] { " ", " EVERYONE " })
        {
            await fixture
                .Mediator.Invoking(x =>
                    x.SendAsync(new CreateGuildRoleCommand(5, name, GuildPermissions.None), token)
                )
                .Should()
                .ThrowAsync<LiteBusMessageInvalidException>();
        }

        fixture.Authorization.Data = new GuildAuthorizationData(
            1,
            true,
            GuildPermissions.ManageProfile
        );
        await fixture
            .Mediator.Invoking(x =>
                x.SendAsync(
                    new UpdateGuildImageCommand(5, emptyImage, "image.png", "image/png"),
                    token
                )
            )
            .Should()
            .ThrowAsync<LiteBusMessageInvalidException>();

        fixture.Guild.RoleWrites.Should().Be(0);
        fixture.Guild.ProfileReads.Should().Be(0);
        fixture.Storage.Uploads.Should().Be(0);
    }

    [Fact]
    public async Task GuildGuardsRunBeforeValidation()
    {
        await using var fixture = await PipelineFixture.CreateAsync();
        fixture.Authorization.Data = new GuildAuthorizationData(1, true, GuildPermissions.None);

        await fixture
            .Mediator.Invoking(x =>
                x.SendAsync(
                    new CreateGuildRoleCommand(5, " ", GuildPermissions.None),
                    TestContext.Current.CancellationToken
                )
            )
            .Should()
            .ThrowAsync<LiteBusMessageDeniedException>();
    }

    [Fact]
    public async Task EmptyAvatarIsRejectedBeforeProfileService()
    {
        await using var fixture = await PipelineFixture.CreateAsync();
        using var image = new MemoryStream();

        await fixture
            .Mediator.Invoking(x =>
                x.SendAsync(
                    new UpdateAvatarCommand(image, "avatar.png", "image/png"),
                    TestContext.Current.CancellationToken
                )
            )
            .Should()
            .ThrowAsync<LiteBusMessageInvalidException>();
    }

    [Fact]
    public async Task NonSeekableImagesRequireAnExplicitPositiveLength()
    {
        using var image = new NonSeekableStream();
        var token = TestContext.Current.CancellationToken;
        (await new UpdateAvatarCommand(image, "avatar.png", "image/png").ValidateAsync(token))
            .IsInvalid.Should()
            .BeTrue();
        (await new UpdateAvatarCommand(image, "avatar.png", "image/png", 0).ValidateAsync(token))
            .IsInvalid.Should()
            .BeTrue();
        (await new UpdateAvatarCommand(image, "avatar.png", "image/png", 1).ValidateAsync(token))
            .IsInvalid.Should()
            .BeFalse();
    }

    [Fact]
    public async Task EditAndDeleteReuseMessageLoadedByGuard()
    {
        await using var fixture = await PipelineFixture.CreateAsync();
        var token = TestContext.Current.CancellationToken;
        var message = fixture.Chat.Message!;

        var result = await fixture.Mediator.SendAsync(
            new EditMessageCommand(10, 42, "edited"),
            token
        );
        result.Content.Should().Be("edited");
        fixture.Chat.Reads.Should().Be(1);
        fixture.Chat.Updated.Should().BeSameAs(message);
        fixture.Notifier.Calls.Should().ContainSingle().Which.Should().Be("EditMessageAsync");

        await fixture.Mediator.SendAsync(new DeleteMessageCommand(10, 42), token);
        fixture.Chat.Reads.Should().Be(2);
        fixture.Chat.Deleted.Should().BeSameAs(message);
        fixture.Notifier.Calls.Should().Equal("EditMessageAsync", "DeleteMessageAsync");
    }

    [Fact]
    public async Task MessageGuardsRejectWrongAuthorOrChannelAndDenyMissingMessages()
    {
        await using var fixture = await PipelineFixture.CreateAsync();
        var token = TestContext.Current.CancellationToken;

        fixture.Chat.Message!.SenderId = 3;
        await fixture
            .Mediator.Invoking(x => x.SendAsync(new EditMessageCommand(10, 42, "x"), token))
            .Should()
            .ThrowAsync<LiteBusMessageDeniedException>();
        await fixture
            .Mediator.Invoking(x => x.SendAsync(new DeleteMessageCommand(10, 42), token))
            .Should()
            .ThrowAsync<LiteBusMessageDeniedException>();

        fixture.Chat.Message.SenderId = 2;
        fixture.Chat.Message.ChannelId = 11;
        await fixture
            .Mediator.Invoking(x => x.SendAsync(new EditMessageCommand(10, 42, "x"), token))
            .Should()
            .ThrowAsync<LiteBusMessageDeniedException>();
        await fixture
            .Mediator.Invoking(x => x.SendAsync(new DeleteMessageCommand(10, 42), token))
            .Should()
            .ThrowAsync<LiteBusMessageDeniedException>();
        fixture.Chat.Updated.Should().BeNull();
        fixture.Chat.Deleted.Should().BeNull();
        fixture.Notifier.Calls.Should().BeEmpty();

        fixture.Chat.Message = null;
        await fixture
            .Mediator.Invoking(x => x.SendAsync(new EditMessageCommand(10, 42, "x"), token))
            .Should()
            .ThrowAsync<LiteBusMessageDeniedException>();
        await fixture
            .Mediator.Invoking(x => x.SendAsync(new DeleteMessageCommand(10, 42), token))
            .Should()
            .ThrowAsync<LiteBusMessageDeniedException>();
        fixture.Chat.Deleted.Should().BeNull();
        fixture.Notifier.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task ChannelAuthorizationRunsBeforeMessageLookup()
    {
        await using var fixture = await PipelineFixture.CreateAsync();
        fixture.Authorization.Data = new GuildAuthorizationData(1, true, GuildPermissions.None);

        await fixture
            .Mediator.Invoking(x =>
                x.SendAsync(
                    new EditMessageCommand(10, 42, "x"),
                    TestContext.Current.CancellationToken
                )
            )
            .Should()
            .ThrowAsync<LiteBusMessageDeniedException>();
        fixture.Chat.Reads.Should().Be(0);
    }

    [Fact]
    public async Task GuildProfileCommandsRequirePermissionBeforeWritingOrUploading()
    {
        await using var fixture = await PipelineFixture.CreateAsync();
        var token = TestContext.Current.CancellationToken;
        using var image = new MemoryStream([1, 2, 3]);
        var updateName = new UpdateGuildNameCommand(5, "  Updated  ");
        var updateImage = new UpdateGuildImageCommand(5, image, "image.png", "image/png");

        fixture.Authorization.Data = new GuildAuthorizationData(1, true, GuildPermissions.None);
        await fixture
            .Mediator.Invoking(x => x.SendAsync(updateName, token))
            .Should()
            .ThrowAsync<LiteBusMessageDeniedException>();
        await fixture
            .Mediator.Invoking(x => x.SendAsync(updateImage, token))
            .Should()
            .ThrowAsync<LiteBusMessageDeniedException>();
        fixture.Guild.ProfileReads.Should().Be(0);
        fixture.Storage.Uploads.Should().Be(0);
        fixture.Notifier.Calls.Should().BeEmpty();

        fixture.Authorization.Data = new GuildAuthorizationData(
            1,
            true,
            GuildPermissions.ManageProfile
        );
        var nameResult = await fixture.Mediator.SendAsync(updateName, token);
        nameResult!.Name.Should().Be("Updated");
        var imageResult = await fixture.Mediator.SendAsync(updateImage, token);
        imageResult!.Image.Should().Be("https://example.test/guild/image.png");
        fixture.Guild.Writes.Should().Be(2);
        fixture.Storage.Uploads.Should().Be(1);
        fixture
            .Notifier.Calls.Should()
            .Equal("GuildProfileChangedAsync", "GuildProfileChangedAsync");
        fixture
            .Notifier.GuildProfiles.Should()
            .Equal(
                (5L, "Updated", (string?)null),
                (5L, "Updated", "https://example.test/guild/image.png")
            );

        fixture.Authorization.Data = new GuildAuthorizationData(
            1,
            false,
            GuildPermissions.ManageProfile
        );
        await fixture
            .Mediator.Invoking(x => x.SendAsync(updateName, token))
            .Should()
            .ThrowAsync<LiteBusMessageDeniedException>();
        fixture.Guild.Writes.Should().Be(2);
        fixture.Notifier.Calls.Should().HaveCount(2);
    }

    [Fact]
    public async Task GuildImageUploadFailureDoesNotUpdateProfile()
    {
        await using var fixture = await PipelineFixture.CreateAsync();
        fixture.Authorization.Data = new GuildAuthorizationData(
            1,
            true,
            GuildPermissions.ManageProfile
        );
        fixture.Storage.Fail = true;
        using var image = new MemoryStream([1]);

        await fixture
            .Mediator.Invoking(x =>
                x.SendAsync(
                    new UpdateGuildImageCommand(5, image, "image.png", "image/png"),
                    TestContext.Current.CancellationToken
                )
            )
            .Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage("Guild image upload failed.");
        fixture.Guild.Writes.Should().Be(0);
        fixture.Notifier.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task GuildProfileSaveFailureDoesNotSendNotification()
    {
        await using var fixture = await PipelineFixture.CreateAsync();
        fixture.Authorization.Data = new GuildAuthorizationData(
            1,
            true,
            GuildPermissions.ManageProfile
        );
        fixture.Guild.FailProfileWrite = true;
        using var image = new MemoryStream([1]);
        var token = TestContext.Current.CancellationToken;

        await fixture
            .Mediator.Invoking(x => x.SendAsync(new UpdateGuildNameCommand(5, "new"), token))
            .Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage("Profile save failed.");
        await fixture
            .Mediator.Invoking(x =>
                x.SendAsync(new UpdateGuildImageCommand(5, image, "image.png", "image/png"), token)
            )
            .Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage("Profile save failed.");
        fixture.Notifier.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task RoleCommandsResolveGuildAndRequireAdministrator()
    {
        await using var fixture = await PipelineFixture.CreateAsync();
        var token = TestContext.Current.CancellationToken;
        var command = new AssignGuildRoleCommand(20, 3);

        fixture.Authorization.Data = new GuildAuthorizationData(1, true, GuildPermissions.None);
        await fixture
            .Mediator.Invoking(x => x.SendAsync(command, token))
            .Should()
            .ThrowAsync<LiteBusMessageDeniedException>();
        fixture.Guild.RoleWrites.Should().Be(0);

        fixture.Authorization.Data = new GuildAuthorizationData(1, true, GuildPermissions.Admin);
        (await fixture.Mediator.SendAsync(command, token)).Should().BeTrue();
        fixture.Authorization.LastGuildId.Should().Be(5);
        fixture.Guild.RoleWrites.Should().Be(1);
        fixture.Guild.LastRoleWriteGuildId.Should().Be(5);

        fixture.Guild.RoleGuildId = null;
        await fixture
            .Mediator.Invoking(x => x.SendAsync(new RemoveGuildRoleCommand(999), token))
            .Should()
            .ThrowAsync<LiteBusMessageDeniedException>();
        fixture.Guild.RoleWrites.Should().Be(1);
    }

    [Fact]
    public async Task GuildCommandsCreateResourcesAndProtectOwner()
    {
        await using var fixture = await PipelineFixture.CreateAsync();
        var token = TestContext.Current.CancellationToken;
        fixture.Authorization.Data = new GuildAuthorizationData(1, true, GuildPermissions.Admin);

        var channel = await fixture.Mediator.SendAsync(
            new CreateGuildChannelCommand(5, null, "new", ChannelType.Text),
            token
        );
        channel.GuildId.Value.Should().Be(5);
        fixture.Guild.ChannelWrites.Should().Be(1);
        fixture.Notifier.Calls.Should().Contain("AddChannelAsync");
        await fixture
            .Mediator.Invoking(x => x.SendAsync(new KickGuildUserCommand(5, 1), token))
            .Should()
            .ThrowAsync<LiteBusMessageDeniedException>();
        fixture.Guild.MembershipWrites.Should().Be(0);
        (await fixture.Mediator.SendAsync(new KickGuildUserCommand(5, 3), token)).Should().BeTrue();
        fixture.Guild.MembershipWrites.Should().Be(1);
        fixture.Notifier.Calls.Should().Contain("LeaveGuildAsync");
        await fixture
            .Mediator.Invoking(x =>
                x.SendAsync(new RemoveGuildChannelCommand(6, channel.Id), token)
            )
            .Should()
            .ThrowAsync<LiteBusMessageDeniedException>();
        fixture.Notifier.Calls.Should().NotContain("RemoveChannelAsync");
        (await fixture.Mediator.SendAsync(new RemoveGuildChannelCommand(5, channel.Id), token))
            .Should()
            .BeTrue();
        fixture.Guild.ChannelWrites.Should().Be(2);
        fixture.Notifier.Calls.Should().Contain("RemoveChannelAsync");

        fixture.Authorization.Data = new GuildAuthorizationData(1, true, GuildPermissions.None);
        await fixture
            .Mediator.Invoking(x =>
                x.SendAsync(
                    new CreateGuildChannelCommand(5, null, "denied", ChannelType.Text),
                    token
                )
            )
            .Should()
            .ThrowAsync<LiteBusMessageDeniedException>();
        fixture.Guild.ChannelWrites.Should().Be(2);
    }

    [Fact]
    public async Task GuildQueriesEnforceMembershipAndMapResults()
    {
        await using var fixture = await PipelineFixture.CreateAsync();
        var token = TestContext.Current.CancellationToken;
        fixture.Authorization.Data = new GuildAuthorizationData(
            1,
            true,
            GuildPermissions.ReadContent
        );

        var guild = await fixture.QueryMediator.QueryAsync(new GetGuildQuery(5), token);
        guild!.Id.Value.Should().Be(5);
        var users = await fixture.QueryMediator.QueryAsync(new GetGuildUsersQuery(5), token);
        users.Should().ContainSingle().Which.Id.Value.Should().Be(2);
        var profiles = await fixture.QueryMediator.QueryAsync(new GetUserGuildsQuery(), token);
        profiles.Should().ContainSingle().Which.Id.Value.Should().Be(5);

        fixture.Authorization.Data = new GuildAuthorizationData(
            1,
            false,
            GuildPermissions.ReadContent
        );
        await fixture
            .QueryMediator.Invoking(x => x.QueryAsync(new GetGuildQuery(5), token))
            .Should()
            .ThrowAsync<LiteBusMessageDeniedException>();
        await fixture
            .QueryMediator.Invoking(x => x.QueryAsync(new GetGuildUsersQuery(5), token))
            .Should()
            .ThrowAsync<LiteBusMessageDeniedException>();
    }

    [Fact]
    public async Task CreationAndInvitationCommandsUseCurrentUserAndGuildPermission()
    {
        await using var fixture = await PipelineFixture.CreateAsync();
        var token = TestContext.Current.CancellationToken;
        var created = await fixture.Mediator.SendAsync(
            new CreateGuildCommand("New guild", null, null, null),
            token
        );
        created.OwnerId.Value.Should().Be(2);
        created.Name.Should().Be("New guild");
        fixture.Notifier.Calls.Should().Contain("JoinGuildAsync");
        fixture.Guild.GuildWrites.Should().Be(1);

        fixture.Authorization.Data = new GuildAuthorizationData(1, true, GuildPermissions.None);
        await fixture
            .Mediator.Invoking(x =>
                x.SendAsync(new CreateGuildInvitationCommand(5, null, 1), token)
            )
            .Should()
            .ThrowAsync<LiteBusMessageDeniedException>();
        fixture.Guild.InvitationWrites.Should().Be(0);

        fixture.Authorization.Data = new GuildAuthorizationData(
            1,
            true,
            GuildPermissions.CreateInvitation
        );
        var invitation = await fixture.Mediator.SendAsync(
            new CreateGuildInvitationCommand(5, null, 1),
            token
        );
        invitation.Code.Should().Be("invite");
        invitation.CreatedBy.Id.Value.Should().Be(2);
        fixture.Guild.InvitationWrites.Should().Be(1);

        (await fixture.QueryMediator.QueryAsync(new GetGuildInvitationQuery("missing"), token))
            .Should()
            .BeNull();
        (await fixture.Mediator.SendAsync(new AcceptGuildInvitationCommand("missing"), token))
            .Should()
            .BeNull();
        fixture.Invitation.LastUserId.Should().Be(2);
    }

    private sealed class PipelineFixture : IAsyncDisposable
    {
        private readonly ServiceProvider provider;

        private PipelineFixture(
            ServiceProvider provider,
            ChatRepository chat,
            GuildRepositoryProxy guild,
            NotifierProxy notifier,
            ImageStorage storage,
            AuthorizationSource authorization,
            InvitationServiceProxy invitation
        )
        {
            this.provider = provider;
            Chat = chat;
            Guild = guild;
            Notifier = notifier;
            Storage = storage;
            Authorization = authorization;
            Invitation = invitation;
            Mediator = provider.GetRequiredService<ICommandMediator>();
            QueryMediator = provider.GetRequiredService<IQueryMediator>();
        }

        public ICommandMediator Mediator { get; }
        public IQueryMediator QueryMediator { get; }
        public ChatRepository Chat { get; }
        public GuildRepositoryProxy Guild { get; }
        public NotifierProxy Notifier { get; }
        public ImageStorage Storage { get; }
        public AuthorizationSource Authorization { get; }
        public InvitationServiceProxy Invitation { get; }

        public static async Task<PipelineFixture> CreateAsync()
        {
            var chat = new ChatRepository();
            var guildRepository = DispatchProxy.Create<
                IPipelineGuildRepositories,
                GuildRepositoryProxy
            >();
            var guild = (GuildRepositoryProxy)guildRepository;
            var realTimeNotifier = DispatchProxy.Create<IRealTimeNotifier, NotifierProxy>();
            var notifier = (NotifierProxy)realTimeNotifier;
            var invitationService = DispatchProxy.Create<
                IGuildInvitationService,
                InvitationServiceProxy
            >();
            var invitation = (InvitationServiceProxy)invitationService;
            var storage = new ImageStorage();
            var authorization = new AuthorizationSource();
            var recipients = new TestRecipientSource();

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddIdGen(1);
            services.AddSingleton<IUserContext>(new UserContext { UserId = 2 });
            services.AddSingleton<IRealTimeRecipientSource>(recipients);
            services.AddSingleton<IUserPresence, InMemoryUserPresence>();
            services.AddSingleton<IChatRepository>(chat);
            services.AddSingleton<IGuildRepository>(guildRepository);
            services.AddSingleton<IGuildRoleRepository>(guildRepository);
            services.AddSingleton<IGuildInvitationRepository>(guildRepository);
            services.AddSingleton<IGuildMutationTransaction>(new InMemoryGuildTransaction());
            services.AddSingleton(realTimeNotifier);
            services.AddSingleton(invitationService);
            services.AddSingleton(DispatchProxy.Create<IUserRepository, UserRepositoryProxy>());
            services.AddSingleton<ISecureStringGenerator, SecureStringGenerator>();
            services.AddSingleton<IImageStorageService>(storage);
            services.AddSingleton(
                DispatchProxy.Create<IUserProfileService, UserProfileServiceProxy>()
            );
            services.AddSingleton<IGuildAuthorizationService>(
                new GuildAuthorizationService(authorization, authorization)
            );
            services.AddLiteBus(liteBus =>
            {
                var assembly = typeof(EditMessageCommand).Assembly;
                liteBus.AddMessaging(c => c.RegisterFromAssembly(assembly));
                liteBus.AddCommands(c =>
                    c.RegisterFromAssembly(assembly).UseUnitOfWork<PipelineUnitOfWork>()
                );
                liteBus.AddQueries(c => c.RegisterFromAssembly(assembly));
                liteBus.AddEvents(c => c.RegisterFromAssembly(assembly));
            });
            return new PipelineFixture(
                services.BuildServiceProvider(),
                chat,
                guild,
                notifier,
                storage,
                authorization,
                invitation
            );
        }

        private sealed class TestRecipientSource : IRealTimeRecipientSource
        {
            public Task<long?> GetGuildIdForChannelAsync(
                long channelId,
                CancellationToken cancellationToken = default
            ) => Task.FromResult<long?>(channelId == 10 ? 5 : null);

            public Task<IReadOnlyList<long>> GetGuildMemberIdsAsync(
                long guildId,
                CancellationToken cancellationToken = default
            ) => Task.FromResult<IReadOnlyList<long>>(guildId == 5 ? [2] : []);

            public Task<IReadOnlyList<long>> GetKnownUserIdsAsync(
                long userId,
                CancellationToken cancellationToken = default
            ) => Task.FromResult<IReadOnlyList<long>>([userId]);
        }

        public class UserProfileServiceProxy : DispatchProxy
        {
            protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
                throw new InvalidOperationException(
                    "The profile service must not run for an invalid command."
                );
        }

        public ValueTask DisposeAsync() => provider.DisposeAsync();
    }

    private sealed class NonSeekableStream : MemoryStream
    {
        public override bool CanSeek => false;
    }

    private sealed class AuthorizationSource : IGuildAuthorizationDataSource
    {
        public GuildAuthorizationData? Data { get; set; } =
            new(1, true, GuildPermissions.SendMessages);
        public long LastGuildId { get; private set; }

        public Task<GuildAuthorizationData?> GetAsync(
            long userId,
            long guildId,
            CancellationToken cancellationToken = default
        )
        {
            LastGuildId = guildId;
            return Task.FromResult(Data);
        }

        public Task<IReadOnlyDictionary<long, GuildAuthorizationData>> GetGuildMembersAsync(
            long guildId,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();
    }

    private sealed class ChatRepository : IChatRepository
    {
        public ChatMessage? Message { get; set; } =
            new()
            {
                Id = 42,
                ChannelId = 10,
                SenderId = 2,
                Content = "original",
            };
        public int Reads { get; private set; }
        public ChatMessage? Updated { get; private set; }
        public ChatMessage? Deleted { get; private set; }

        public Task<ChatMessage?> GetMessageAsync(
            long messageId,
            CancellationToken cancellationToken = default
        )
        {
            Reads++;
            return Task.FromResult(Message);
        }

        public Task<long?> GetGuildIdForChannelAsync(
            long guildChannelId,
            CancellationToken cancellationToken = default
        ) => Task.FromResult<long?>(5);

        public Task UpdateAsync(ChatMessage message, CancellationToken cancellationToken = default)
        {
            Updated = message;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(ChatMessage message, CancellationToken cancellationToken = default)
        {
            Deleted = message;
            return Task.CompletedTask;
        }

        public IQueryable<ChatMessage> MessagesForChannel(long guildChannelId) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<ChatMessage>> GetMessagesAsync(
            long guildChannelId,
            QueryDirection direction,
            long? cursor = null,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task AddAsync(ChatMessage message, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class InMemoryGuildTransaction : IGuildMutationTransaction
    {
        public Task<bool> PrepareAsync(
            long guildId,
            Func<CancellationToken, Task<bool>> prepare,
            CancellationToken cancellationToken
        ) => prepare(cancellationToken);

        public Task CommitAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<TResult> ExecuteAsync<TResult>(
            long guildId,
            Func<CancellationToken, Task<TResult>> mutation,
            CancellationToken cancellationToken
        ) => mutation(cancellationToken);
    }

    private sealed class PipelineUnitOfWork(IGuildRepository repository) : IUnitOfWork
    {
        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            ((GuildRepositoryProxy)repository).CommitProfile();
            return Task.CompletedTask;
        }
    }

    public interface IPipelineGuildRepositories
        : IGuildRepository,
            IGuildInvitationRepository,
            IGuildRoleRepository { }

    public class GuildRepositoryProxy : DispatchProxy
    {
        public int ProfileReads { get; private set; }
        public int Writes { get; private set; }
        public int RoleWrites { get; private set; }
        public int ChannelWrites { get; private set; }
        public int MembershipWrites { get; private set; }
        public int GuildWrites { get; private set; }
        public int InvitationWrites { get; private set; }
        public long? LastRoleWriteGuildId { get; private set; }
        public long? RoleGuildId { get; set; } = 5;
        public bool FailProfileWrite { get; set; }
        private readonly GuildProfile profile = new() { Id = 5, Name = "Original" };
        private (string Name, string? Image) savedProfile = ("Original", null);

        public void CommitProfile()
        {
            if (savedProfile == (profile.Name, profile.Image))
                return;
            if (FailProfileWrite)
                throw new InvalidOperationException("Profile save failed.");
            savedProfile = (profile.Name, profile.Image);
            Writes++;
        }

        private readonly Guild guild = new()
        {
            Id = 5,
            OwnerId = 1,
            Owner = new User { Id = 1, Username = "owner" },
            GuildProfile = new GuildProfile { Id = 5, Name = "Original" },
            GuildUsers = [new GuildMembership { UserId = 2 }],
            Channels = [],
            Roles = [],
        };

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod?.Name)
            {
                case nameof(IGuildRepository.GetProfileAsync):
                    ProfileReads++;
                    return Task.FromResult<GuildProfile?>(profile);
                case nameof(IGuildRoleRepository.GetRoleGuildIdAsync):
                    return Task.FromResult(RoleGuildId);
                case nameof(IGuildRoleRepository.SaveAssignmentAsync):
                    RoleWrites++;
                    LastRoleWriteGuildId = (long)(
                        args?[0] ?? throw new InvalidOperationException("Missing guild ID.")
                    );
                    return Task.CompletedTask;
                case nameof(IGuildRepository.GetByIdAsync):
                    return Task.FromResult<Guild?>(guild);
                case nameof(IGuildRoleRepository.LoadHierarchyAsync):
                    var moderator = new GuildRole
                    {
                        Id = 21,
                        GuildId = 5,
                        Priority = 2,
                        Permissions = GuildPermissions.Admin,
                    };
                    var assignable = new GuildRole
                    {
                        Id = 20,
                        GuildId = 5,
                        Priority = 1,
                    };
                    var actor = new GuildMembership
                    {
                        GuildId = 5,
                        UserId = 2,
                        Roles = [moderator],
                    };
                    var target = new GuildMembership
                    {
                        GuildId = 5,
                        UserId = 3,
                        Roles = [],
                    };
                    var owner = new GuildMembership { UserId = guild.OwnerId, Roles = [] };
                    return Task.FromResult<GuildHierarchyState?>(
                        new(
                            guild.OwnerId,
                            [moderator, assignable, new GuildRole { IsEveryone = true }],
                            [owner, actor, target]
                        )
                    );
                case nameof(IGuildRepository.GetForUserAsync):
                    return Task.FromResult(new List<GuildProfile> { profile });
                case nameof(IGuildRepository.GetUserListAsync):
                    return Task.FromResult<IReadOnlyList<User>>([
                        new User { Id = 2, Username = "member" },
                    ]);
                case nameof(IGuildRepository.AddChannelAsync):
                    ChannelWrites++;
                    guild.Channels.Add((GuildChannel)args![0]!);
                    return Task.CompletedTask;
                case nameof(IGuildRepository.GetChannelAsync):
                    return Task.FromResult(
                        guild.Channels.SingleOrDefault(x =>
                            x.GuildId == (long)args![0]! && x.Id == (long)args[1]!
                        )
                    );
                case nameof(IGuildRepository.RemoveChannel):
                    if (!guild.Channels.Remove((GuildChannel)args![0]!))
                        throw new InvalidOperationException(
                            "Expected the channel loaded by the guard."
                        );
                    ChannelWrites++;
                    return null;
                case nameof(IGuildRepository.RemoveMembership):
                    MembershipWrites++;
                    return null;
                case nameof(IGuildRepository.AddAsync):
                    GuildWrites++;
                    return Task.CompletedTask;
                case nameof(IGuildInvitationRepository.AddInvitationAsync):
                    InvitationWrites++;
                    return Task.CompletedTask;
                default:
                    throw new NotSupportedException(
                        $"Unexpected guild repository call: {targetMethod?.Name}"
                    );
            }
        }
    }

    public class InvitationServiceProxy : DispatchProxy
    {
        public long LastUserId { get; private set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod?.Name)
            {
                case nameof(IGuildInvitationService.GetInvitationAsync):
                    return Task.FromResult<GuildInvitation?>(null);
                case nameof(IGuildInvitationService.AcceptInvitationAsync):
                    LastUserId = (long)(
                        args?[0] ?? throw new InvalidOperationException("Missing user ID.")
                    );
                    return Task.FromResult<Guild?>(null);
                default:
                    throw new NotSupportedException(
                        $"Unexpected invitation service call: {targetMethod?.Name}"
                    );
            }
        }
    }

    public class UserRepositoryProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IUserRepository.GetUserAsync))
                return Task.FromResult<User?>(new User { Id = 2, Username = "member" });
            throw new NotSupportedException(
                $"Unexpected user repository call: {targetMethod?.Name}"
            );
        }
    }

    private sealed class SecureStringGenerator : ISecureStringGenerator
    {
        public string GenerateInvitationCode() => "invite";
    }

    public class NotifierProxy : DispatchProxy
    {
        public List<string> Calls { get; } = [];
        public List<(long GuildId, string Name, string? Image)> GuildProfiles { get; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Calls.Add(
                targetMethod?.Name
                    ?? throw new InvalidOperationException("Missing notifier method.")
            );
            if (targetMethod.Name == nameof(IRealTimeNotifier.GuildProfileChangedAsync))
            {
                var guildId = (long)args![0]!;
                var profile = (GuildProfile)args[1]!;
                GuildProfiles.Add((guildId, profile.Name, profile.Image));
            }
            return Task.CompletedTask;
        }
    }

    private sealed class ImageStorage : IImageStorageService
    {
        public int Uploads { get; private set; }
        public bool Fail { get; set; }

        public Task<ImageUploadResult> UploadGuildImageAsync(
            long guildId,
            Stream content,
            string fileName,
            string? contentType,
            CancellationToken cancellationToken = default
        )
        {
            Uploads++;
            if (Fail)
                return Task.FromResult(
                    new ImageUploadResult(false, Error: new IOException("Upload failed."))
                );
            return Task.FromResult(
                new ImageUploadResult(true, new Uri("https://example.test/guild/image.png"))
            );
        }

        public Task<ImageUploadResult> UploadUserAvatarAsync(
            long userId,
            Stream content,
            string fileName,
            string? contentType,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task DeleteAsync(
            string resourceName,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();
    }
}

