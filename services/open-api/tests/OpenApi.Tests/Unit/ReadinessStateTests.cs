using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using MiniK8s.OpenApi.Services;
using Moq;
using NUnit.Framework;

namespace MiniK8s.OpenApi.Tests.Unit;

[TestFixture]
[Category("Unit")]
public sealed class ReadinessStateTests
{
    [Test]
    public void Constructor_NullArguments_ThrowArgumentNullException()
    {
        var lifetime = new Mock<IHostApplicationLifetime>();
        Assert.Throws<ArgumentNullException>(() => new ReadinessState(null!, NullLogger<ReadinessState>.Instance));
        Assert.Throws<ArgumentNullException>(() => new ReadinessState(lifetime.Object, null!));
    }

    [Test]
    public void ApplicationStoppingSignal_FlipsReadinessToFalse()
    {
        using var stoppingCts = new CancellationTokenSource();
        var lifetime = new Mock<IHostApplicationLifetime>();
        lifetime.SetupGet(l => l.ApplicationStopping).Returns(stoppingCts.Token);

        using var state = new ReadinessState(lifetime.Object, NullLogger<ReadinessState>.Instance);
        Assert.That(state.IsReady, Is.True);

        stoppingCts.Cancel();
        Assert.That(state.IsReady, Is.False);

        // Calling MarkNotReady repeatedly remains idempotent and safe
        state.MarkNotReady();
        Assert.That(state.IsReady, Is.False);
    }

    [Test]
    public void Dispose_UnregistersStoppingCallback()
    {
        using var stoppingCts = new CancellationTokenSource();
        var lifetime = new Mock<IHostApplicationLifetime>();
        lifetime.SetupGet(l => l.ApplicationStopping).Returns(stoppingCts.Token);

        var state = new ReadinessState(lifetime.Object, NullLogger<ReadinessState>.Instance);
        state.Dispose();

        stoppingCts.Cancel();
        Assert.That(state.IsReady, Is.True);
    }
}
