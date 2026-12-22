using Portal.Core.Battery;
using Portal.Core.Battery.Backends;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>Check runs only: the simulated laptop can answer a limit write late, never, or late and prompt in turn.</summary>
public sealed class FakeWriteAnswerTests
{
    [Theory]
    [InlineData("""{"Version":1}""", FakeWriteAnswer.Now)]
    [InlineData("""{"Version":1,"WriteAnswer":"now"}""", FakeWriteAnswer.Now)]
    [InlineData("""{"Version":1,"WriteAnswer":"slow"}""", FakeWriteAnswer.Slow)]
    [InlineData("""{"Version":1,"WriteAnswer":"never"}""", FakeWriteAnswer.Never)]
    [InlineData("""{"Version":1,"WriteAnswer":"alternating"}""", FakeWriteAnswer.Alternating)]
    public void The_start_file_names_the_write_answer(string json, FakeWriteAnswer expected)
    {
        CheckRunStart start = CheckRunStart.Parse(json);
        Assert.True(start.FromFile);
        Assert.Equal(expected, start.WriteAnswer);

        var battery = new FakeBattery();
        start.ApplyTo(battery);
        Assert.Equal(expected, battery.Backend.SimulatedWriteAnswer);
    }

    [Fact]
    public void An_unknown_write_answer_gives_the_defaults()
    {
        CheckRunStart start = CheckRunStart.Parse("""{"Version":1,"WriteAnswer":"sometimes"}""");
        Assert.False(start.FromFile);
        Assert.Equal(FakeWriteAnswer.Now, start.WriteAnswer);
    }

    [Fact]
    public void A_normal_start_never_reads_the_file()
    {
        Assert.Same(CheckRunStart.Default, CheckRunStart.Load(checkRun: false, Path.GetTempPath()));
    }

    [Fact]
    public async Task Alternating_answers_the_first_write_late_and_the_second_at_once()
    {
        var battery = new FakeBattery();
        battery.Backend.SimulatedWriteAnswer = FakeWriteAnswer.Alternating;
        using var cts = new CancellationTokenSource();

        Task<BackendWriteResult> first = battery.Backend.ApplyAsync(new ChargeLimitRequest { Limit = 60 }, cts.Token);
        BackendWriteResult second = await battery.Backend.ApplyAsync(new ChargeLimitRequest { Limit = 70 });

        Assert.False(first.IsCompleted);
        Assert.True(second.Success);
        Assert.Equal(70, battery.Limit);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.Equal(70, battery.Limit);
    }

    [Fact]
    public async Task Never_waits_until_cancelled_and_writes_nothing()
    {
        var battery = new FakeBattery();
        int before = battery.Limit;
        battery.Backend.SimulatedWriteAnswer = FakeWriteAnswer.Never;
        using var cts = new CancellationTokenSource();

        Task<BackendWriteResult> write = battery.Backend.ApplyAsync(new ChargeLimitRequest { Limit = 60 }, cts.Token);
        await Task.Delay(50);
        Assert.False(write.IsCompleted);

        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => write);
        Assert.Equal(before, battery.Limit);
    }
}
