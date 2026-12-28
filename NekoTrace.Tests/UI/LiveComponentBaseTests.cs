namespace NekoTrace.Tests.UI;

using Bunit;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NekoTrace.Web.UI.Components;
using System.Globalization;
using Xunit;
using TestContext = Xunit.TestContext;

public sealed class LiveComponentBaseTests : BunitContext
{
    private static readonly TimeSpan sInterval = TimeSpan.FromMilliseconds(LiveComponentBase.REFRESH_INTERVAL_MS);

    private readonly FakeTimeProvider mTime = new();

    public LiveComponentBaseTests()
    {
        this.Services.AddSingleton<TimeProvider>(mTime);
    }

    [Fact]
    public void RequestRefresh_RendersTheFirstChangeImmediately()
    {
        var component = this.Render<LiveComponent>();

        component.Instance.Change();

        component.WaitForAssertion(() => component.MarkupMatches("Changes: 1"));
        Assert.Equal(2, component.RenderCount);
    }

    [Fact]
    public void RequestRefresh_RendersOnceForTheChangesInAnInterval()
    {
        var component = this.Render<LiveComponent>();
        component.Instance.Change();
        component.WaitForAssertion(() => component.MarkupMatches("Changes: 1"));

        component.Instance.Change();
        component.Instance.Change();
        component.Instance.Change();

        mTime.Advance(sInterval - TimeSpan.FromMilliseconds(1));
        component.MarkupMatches("Changes: 1");

        mTime.Advance(TimeSpan.FromMilliseconds(1));
        component.WaitForAssertion(() => component.MarkupMatches("Changes: 4"));

        Assert.Equal(3, component.RenderCount);
    }

    [Fact]
    public void RequestRefresh_KeepsTheIntervalAfterALaterRender()
    {
        var component = this.Render<LiveComponent>();
        component.Instance.Change();
        component.WaitForAssertion(() => component.MarkupMatches("Changes: 1"));

        component.Instance.Change();
        mTime.Advance(sInterval);
        component.WaitForAssertion(() => component.MarkupMatches("Changes: 2"));

        component.Instance.Change();
        component.MarkupMatches("Changes: 2");

        mTime.Advance(sInterval);
        component.WaitForAssertion(() => component.MarkupMatches("Changes: 3"));

        Assert.Equal(4, component.RenderCount);
    }

    [Fact]
    public void RequestRefresh_StopsRenderingWhenNothingElseChanges()
    {
        var component = this.Render<LiveComponent>();
        component.Instance.Change();
        component.WaitForAssertion(() => component.MarkupMatches("Changes: 1"));

        mTime.Advance(sInterval);
        mTime.Advance(sInterval);

        // The clock doesn't advance again, so this change only renders if the throttle has been lifted.
        component.Instance.Change();
        component.WaitForAssertion(() => component.MarkupMatches("Changes: 2"));

        Assert.Equal(3, component.RenderCount);
    }

    [Fact]
    public void RequestRefresh_ShowsAChangeThatArrivesDuringALaterRender()
    {
        var component = this.Render<LiveComponent>();
        component.Instance.Change();
        component.WaitForAssertion(() => component.MarkupMatches("Changes: 1"));

        component.Instance.ChangesDuringNextRender = true;
        component.Instance.Change();
        mTime.Advance(sInterval);
        component.WaitForAssertion(() => component.MarkupMatches("Changes: 2"));

        mTime.Advance(sInterval);
        component.WaitForAssertion(() => component.MarkupMatches("Changes: 3"));
    }

    [Fact]
    public void RequestRefresh_DoesNotWaitForTheDispatcherThatRequestedIt()
    {
        var component = this.Render<LiveComponent>();

        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new BlockedSynchronizationContext());
        try
        {
            component.Instance.Change();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }

        component.Instance.Change();
        mTime.Advance(sInterval);

        component.WaitForAssertion(() => component.MarkupMatches("Changes: 2"));
    }

    [Fact]
    public async Task RequestRefresh_RendersInTheCultureThatTheComponentStartedWith()
    {
        var previousCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");

        IRenderedComponent<LiveComponent> component;
        try
        {
            component = this.Render<LiveComponent>();
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }

        await Task.Run(
            () =>
            {
                CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
                component.Instance.Change();
            },
            TestContext.Current.CancellationToken
        );

        component.WaitForAssertion(() => component.MarkupMatches("Changes: 1"));
        Assert.Equal("de-DE", component.Instance.RenderedCulture);
    }

    /// <summary>
    /// Never runs the work that is posted to it.
    /// </summary>
    private sealed class BlockedSynchronizationContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) { }
    }

    /// <summary>
    /// Shows how many times <see cref="Change"/> was called before the render.
    /// </summary>
#pragma warning disable CA1812 // Avoid uninstantiated internal classes: bUnit creates it
    private sealed class LiveComponent : LiveComponentBase
    {
        private int mChangeCount;

        public bool ChangesDuringNextRender { get; set; }

        public string? RenderedCulture { get; private set; }

        public void Change()
        {
            Interlocked.Increment(ref mChangeCount);

            this.RequestRefresh();
        }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            this.RenderedCulture = CultureInfo.CurrentCulture.Name;

            builder.AddContent(0, $"Changes: {Volatile.Read(ref mChangeCount)}");

            if (this.ChangesDuringNextRender)
            {
                this.ChangesDuringNextRender = false;
                this.Change();
            }
        }
    }
#pragma warning restore CA1812
}
