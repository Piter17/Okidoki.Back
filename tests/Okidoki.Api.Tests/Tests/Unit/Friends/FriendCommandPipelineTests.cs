using System.Reflection;
using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Events;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Okidoki.App.Exceptions;
using Okidoki.App.Handlers.Events.Friend;
using Okidoki.App.Infrastructure.Commands.Friend;
using Okidoki.App.Infrastructure.Events;
using Okidoki.App.Interfaces.Repositories;
using Okidoki.App.Interfaces.Services;
using Okidoki.App.Interfaces.Services.RealTime;
using Okidoki.App.Services;
using Okidoki.Domain.Entities;

namespace Okidoki.Api.Tests.Tests.Unit.Friends;

public sealed class FriendCommandPipelineTests
{
    [Theory]
    [InlineData(99, SendFriendRequestOutcome.TargetNotFound)]
    [InlineData(20, SendFriendRequestOutcome.Self)]
    [InlineData(10, SendFriendRequestOutcome.AlreadyFriends)]
    public async Task ValidatorRejectsInvalidRequestsBeforeOpeningTransaction(
        long targetId,
        SendFriendRequestOutcome outcome
    )
    {
        await using var fixture = new Fixture();
        if (outcome == SendFriendRequestOutcome.AlreadyFriends)
            fixture.Repository.Relation = new FriendRelation { UserAId = 10, UserBId = 20 };

        var exception = await fixture
            .Commands.Invoking(x =>
                x.SendAsync(
                    new SendFriendRequestByIdCommand(targetId),
                    TestContext.Current.CancellationToken
                )
            )
            .Should()
            .ThrowAsync<FriendRequestValidationException>();
        exception.Which.Outcome.Should().Be(outcome);
        fixture.Transaction.Executions.Should().Be(0);
        fixture.Notifier.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task SendRechecksFriendshipUnderLockAndReusesResolvedTarget()
    {
        await using var fixture = new Fixture();
        fixture.Transaction.BeforeOperation = () =>
            fixture.Repository.Relation = new FriendRelation { UserAId = 10, UserBId = 20 };

        var result = await fixture.Commands.SendAsync(
            new SendFriendRequestByUsernameCommand("target"),
            TestContext.Current.CancellationToken
        );

        result.Outcome.Should().Be(SendFriendRequestOutcome.AlreadyFriends);
        fixture.Users.Reads.Should().Be(1);
        fixture.Transaction.Pair.Should().Be(new FriendPair(10, 20));
        fixture.Repository.Requests.Should().BeEmpty();
        fixture.Notifier.Calls.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothAcceptancePathsNotifyBothFriends(bool reciprocal)
    {
        await using var fixture = new Fixture();
        var token = TestContext.Current.CancellationToken;
        (await fixture.Commands.SendAsync(new SendFriendRequestByUsernameCommand("target"), token))
            .Outcome.Should()
            .Be(SendFriendRequestOutcome.Success);
        fixture.Users.Reads.Should().Be(2);
        fixture.Notifier.Calls.Should().Equal(("FriendRequestSentAsync", 10L, 20L));

        fixture.Actor.UserId = 10;
        if (reciprocal)
            (await fixture.Commands.SendAsync(new SendFriendRequestByIdCommand(20), token))
                .Outcome.Should()
                .Be(SendFriendRequestOutcome.Success);
        else
            (await fixture.Commands.SendAsync(new AcceptFriendRequestCommand(20), token))
                .Should()
                .BeTrue();

        fixture
            .Notifier.Calls.Skip(1)
            .Should()
            .BeEquivalentTo([("FriendAddedAsync", 10L, 20L), ("FriendAddedAsync", 20L, 10L)]);
        fixture.Repository.Requests.Should().OnlyContain(x => x.State == InvitationState.Accepted);
        (await fixture.Commands.SendAsync(new AcceptFriendRequestCommand(20), token))
            .Should()
            .BeFalse();
        fixture.Notifier.Calls.Should().HaveCount(3);
    }

    [Fact]
    public async Task FriendshipNotificationsAreSentSequentially()
    {
        var notifier = DispatchProxy.Create<IRealTimeNotifier, NotifierProxy>();
        var proxy = (NotifierProxy)notifier;
        var firstNotification = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        proxy.FirstNotification = firstNotification.Task;
        var relation = new FriendRelation
        {
            UserAId = 10,
            UserBId = 20,
            UserA = new User { Id = 10, Username = "U1" },
            UserB = new User { Id = 20, Username = "U2" },
        };

        var handling = new FriendEventHandler(notifier).HandleAsync(
            new FriendshipCreatedEvent(relation),
            TestContext.Current.CancellationToken
        );

        proxy.Calls.Should().Equal(("FriendAddedAsync", 10L, 20L));
        firstNotification.SetResult();
        await handling;
        proxy.Calls.Should().Equal(("FriendAddedAsync", 10L, 20L), ("FriendAddedAsync", 20L, 10L));
    }

    [Fact]
    public async Task RevocationIsReportedOnceAndReopeningDoesNotNotifyAgain()
    {
        await using var fixture = new Fixture();
        var token = TestContext.Current.CancellationToken;
        await fixture.Commands.SendAsync(new SendFriendRequestByIdCommand(10), token);
        (await fixture.Commands.SendAsync(new RevokeFriendRequestCommand(10), token))
            .Should()
            .BeTrue();
        (await fixture.Commands.SendAsync(new RevokeFriendRequestCommand(10), token))
            .Should()
            .BeFalse();
        await fixture.Commands.SendAsync(new SendFriendRequestByIdCommand(10), token);
        fixture
            .Notifier.Calls.Should()
            .Equal(("FriendRequestSentAsync", 10L, 20L), ("FriendRequestRevokedAsync", 10L, 20L));
        fixture
            .Repository.Requests.Should()
            .ContainSingle()
            .Which.State.Should()
            .Be(InvitationState.Sent);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly ServiceProvider provider;
        public UserContext Actor { get; } = new() { UserId = 20 };
        public Repository Repository { get; } = new();
        public Transaction Transaction { get; } = new();
        public UserRepositoryProxy Users { get; }
        public NotifierProxy Notifier { get; }
        public ICommandMediator Commands => provider.GetRequiredService<ICommandMediator>();

        public Fixture()
        {
            var users = DispatchProxy.Create<IUserRepository, UserRepositoryProxy>();
            Users = (UserRepositoryProxy)users;
            var notifier = DispatchProxy.Create<IRealTimeNotifier, NotifierProxy>();
            Notifier = (NotifierProxy)notifier;
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IUserContext>(Actor);
            services.AddSingleton<IFriendRepository>(Repository);
            services.AddSingleton<IFriendPairTransaction>(Transaction);
            services.AddSingleton(users);
            services.AddSingleton(notifier);
            services.AddScoped<IFriendRequestService, FriendRequestService>();
            services.AddLiteBus(bus =>
            {
                var assembly = typeof(SendFriendRequestByIdCommand).Assembly;
                bus.AddMessaging(c => c.RegisterFromAssembly(assembly));
                bus.AddCommands(c => c.RegisterFromAssembly(assembly));
                bus.AddEvents(c => c.RegisterFromAssembly(assembly));
            });
            provider = services.BuildServiceProvider();
        }

        public ValueTask DisposeAsync() => provider.DisposeAsync();
    }

    private sealed class Repository : IFriendRepository
    {
        public List<FriendRequest> Requests { get; } = [];
        public FriendRelation? Relation { get; set; }

        public Task<bool> AreFriendsAsync(
            FriendPair pair,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(Relation is not null);

        public Task<FriendPairState> LoadPairAsync(
            FriendPair pair,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(new FriendPairState(pair, Relation, Requests));

        public Task AddRequestAsync(
            FriendRequest request,
            CancellationToken cancellationToken = default
        )
        {
            Requests.Add(request);
            return Task.CompletedTask;
        }

        public Task AddRelationAsync(
            FriendRelation relation,
            CancellationToken cancellationToken = default
        )
        {
            Relation = relation;
            return Task.CompletedTask;
        }

        public Task<List<FriendRelation>> GetFriendsAsync(
            long userId,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<List<FriendRequest>> GetReceivedRequestsAsync(
            long userId,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();

        public Task<List<FriendRequest>> GetSentRequestsAsync(
            long userId,
            CancellationToken cancellationToken = default
        ) => throw new NotSupportedException();
    }

    private sealed class Transaction : IFriendPairTransaction
    {
        public int Executions { get; private set; }
        public FriendPair Pair { get; private set; }
        public Action? BeforeOperation { get; set; }

        public Task<TResult> ExecuteAsync<TResult>(
            FriendPair pair,
            Func<CancellationToken, Task<TResult>> operation,
            CancellationToken cancellationToken = default
        )
        {
            Executions++;
            Pair = pair;
            BeforeOperation?.Invoke();
            return operation(cancellationToken);
        }
    }

    public class UserRepositoryProxy : DispatchProxy
    {
        public int Reads { get; private set; }
        private readonly User sender = new() { Id = 20, Username = "sender" };
        private readonly User target = new() { Id = 10, Username = "target" };

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            Reads++;
            return method?.Name switch
            {
                nameof(IUserRepository.GetUserAsync) => Task.FromResult(
                    (long)args![0]! == sender.Id ? sender
                    : (long)args[0]! == target.Id ? target
                    : null
                ),
                nameof(IUserRepository.GetByUsernameAsync) => Task.FromResult(
                    (string)args![0]! == target.Username ? target : null
                ),
                _ => throw new NotSupportedException(method?.Name),
            };
        }
    }

    public class NotifierProxy : DispatchProxy
    {
        public List<(string Event, long Recipient, long OtherUser)> Calls { get; } = [];
        public Task? FirstNotification { get; set; }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            var name = method?.Name
                ?? throw new InvalidOperationException("Missing notifier method.");
            var other = name switch
            {
                nameof(IRealTimeNotifier.FriendRequestSentAsync)
                or nameof(IRealTimeNotifier.FriendAddedAsync) => ((User)args![1]!).Id,
                nameof(IRealTimeNotifier.FriendRequestRevokedAsync) => (long)args![1]!,
                _ => throw new NotSupportedException(name),
            };
            Calls.Add((name, (long)args![0]!, other));
            return Calls.Count == 1 && FirstNotification is not null
                ? FirstNotification
                : Task.CompletedTask;
        }
    }
}

