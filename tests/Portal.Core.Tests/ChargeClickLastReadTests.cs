using Portal.Core.Battery;
using Portal.Core.Battery.Backends;
using Xunit;

namespace Portal.Core.Tests;

/// <summary>
/// The age of a click is checked after the very last read of the laptop, right before the write (or right before the
/// request goes to the administrator helper), for every backend and every action: whichever read hung past
/// <see cref="ChargeWriteLock.ClickValidFor"/>, nothing is written and the saved intent is the one from before the click.
/// Unattended work has no click and still writes.
/// </summary>
public sealed class ChargeClickLastReadTests : IDisposable
{
    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override long GetTimestamp() => Now.UtcTicks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    }

    /// <summary>Counts the reads of the laptop; the read with the number <see cref="HangAt"/> runs <see cref="OnHang"/> before it answers.</summary>
    private sealed class Reads
    {
        public int Count { get; private set; }
        public int BeforeFirstWrite { get; private set; } = -1;
        public int Writes { get; private set; }
        public int? HangAt { get; set; }
        public Action? OnHang { get; set; }

        public void Read()
        {
            if (++Count == HangAt) OnHang?.Invoke();
        }

        public void Write()
        {
            Writes++;
            if (BeforeFirstWrite < 0) BeforeFirstWrite = Count;
        }

        public void Restart() => (Count, BeforeFirstWrite, Writes) = (0, -1, 0);
    }

    private sealed class CountingDriver(Reads reads) : ILenovoEnergyDriver
    {
        private readonly FakeEnergyDriver _inner = new();
        public bool DenyWrites { get; set; }
        public Action? OnWriteCall { get; set; }

        /// <summary>The laptop changed by itself or by another tool.</summary>
        public void TurnOffElsewhere() => _inner.ModeWord = 0;

        public DeviceIoResult Send(uint input)
        {
            if (input == LenovoConservationBackend.QueryCode)
            {
                reads.Read();
                return _inner.Send(input);
            }
            OnWriteCall?.Invoke();
            if (DenyWrites) return new DeviceIoResult(false, 0, DeviceIoResult.ErrorAccessDenied);
            reads.Write();
            return _inner.Send(input);
        }
    }

    private sealed class CountingWmi(FakeWmiReader inner, Reads reads) : IWmiReader
    {
        public IReadOnlyList<IReadOnlyDictionary<string, object?>> Query(string wmiNamespace, string wql)
        {
            reads.Read();
            return inner.Query(wmiNamespace, wql);
        }

        public IReadOnlyDictionary<string, object?>? InvokeGetter(string wmiNamespace, string className, string methodName,
            IReadOnlyDictionary<string, object> arguments) => inner.InvokeGetter(wmiNamespace, className, methodName, arguments);
    }

    /// <summary>One laptop with its own state folder, clock and write lock.</summary>
    private sealed class Laptop
    {
        public required ChargeLimitController Controller { get; init; }
        public required ManualTime Time { get; init; }
        public required ChargeWriteLock Lock { get; init; }
        public required Reads Reads { get; init; }
        public required ChargeIntentStore Intents { get; init; }
        public required Action TurnOffElsewhere { get; init; }
        public required string Folder { get; init; }
        public CountingDriver? Driver { get; init; }
        public required List<BatteryWritePlan> HelperPlans { get; init; }
        public required CallbackExecutor Executor { get; init; }

        public void HangLongAt(int read)
        {
            Reads.HangAt = read;
            Reads.OnHang = () => Time.Now += ChargeWriteLock.ClickValidFor + TimeSpan.FromSeconds(1);
        }
    }

    public enum Kind { Simulated, Lenovo, Dell, Hp }

    public enum Click { MenuOn, SwitchOn, WelcomeOn, PageOn, MenuOff, PageOff, Restore, TopUp, StopTopUp, TurnOffWithoutOriginals }

    /// <summary>Stands in for the administrator helper: the values the plan writes are what the laptop reports from then on.</summary>
    private static void PlayHelper(FakeWmiReader wmi, BatteryWritePlan plan)
    {
        foreach (BatteryWriteStep step in plan.Steps.Where(s => s.Kind == BatteryWriteStepKind.WmiMethod))
        {
            string name = step.Arguments.First(a => a.Name is "AttributeName" or "Name").Value;
            string value = step.Arguments.First(a => a.Name is "AttributeValue" or "Value").Value;
            foreach (var row in wmi.Rows.Where(r => r.Key.Contains($"'{name}'", StringComparison.Ordinal)).SelectMany(r => r.Value))
                row["CurrentValue"] = row["CurrentValue"] switch
                {
                    uint => uint.Parse(value, System.Globalization.CultureInfo.InvariantCulture),
                    string[] => new[] { value },
                    _ => value,
                };
        }
    }

    private readonly List<string> _folders = new();

    public void Dispose()
    {
        foreach (string folder in _folders)
            try { Directory.Delete(folder, recursive: true); } catch { }
    }

    private Laptop Create(Kind kind)
    {
        string folder = Path.Combine(Path.GetTempPath(), "bcp-last-read-" + Guid.NewGuid().ToString("N"));
        _folders.Add(folder);
        var time = new ManualTime();
        var writeLock = new ChargeWriteLock(time);
        var reads = new Reads();
        var gate = new WriteGateContext { BetaOptIn = () => true, HelperCanChangeLimits = true };
        var plans = new List<BatteryWritePlan>();
        FakeWmiReader? helped = null;
        var executor = new CallbackExecutor(plan => { plans.Add(plan); reads.Write(); if (helped is not null) PlayHelper(helped, plan); });
        IChargeLimitBackend backend;
        Action turnOff;
        CountingDriver? driver = null;
        switch (kind)
        {
            case Kind.Simulated:
                var battery = new FakeBattery(time);
                battery.Backend.StateReadStarted += reads.Read;
                battery.Backend.LimitWriteStarted += _ => reads.Write();
                backend = battery.Backend;
                turnOff = () => battery.Backend.SetLimitAsync(100).GetAwaiter().GetResult();
                break;
            case Kind.Lenovo:
                var lenovo = new FakeWmiReader();
                lenovo.Add("Win32_ComputerSystem", new() { ["Manufacturer"] = "LENOVO" });
                driver = new CountingDriver(reads);
                backend = new LenovoConservationBackend(lenovo, executor, driver, time) { GateContext = gate };
                turnOff = driver.TurnOffElsewhere;
                break;
            case Kind.Dell:
                var dell = new FakeWmiReader();
                dell.Add("AttributeName='PrimaryBattChargeCfg'", new() { ["CurrentValue"] = new[] { "Standard" }, ["PossibleValue"] = new[] { "Standard", "Express", "Custom" } });
                dell.Add("AttributeName='CustomChargeStart'", new() { ["CurrentValue"] = 50u, ["LowerBound"] = 50u, ["UpperBound"] = 95u });
                dell.Add("AttributeName='CustomChargeStop'", new() { ["CurrentValue"] = 100u, ["LowerBound"] = 55u, ["UpperBound"] = 100u });
                backend = new DellChargeLimitBackend(new CountingWmi(dell, reads), executor, time) { GateContext = gate };
                turnOff = () => dell.Rows["AttributeName='PrimaryBattChargeCfg'"][0]["CurrentValue"] = new[] { "Standard" };
                helped = dell;
                break;
            case Kind.Hp:
                var hp = new FakeWmiReader();
                hp.Add("Name='Battery Care Function'", new() { ["CurrentValue"] = "100% (off)", ["PossibleValues"] = new[] { "80%", "100% (off)" } });
                backend = new HpChargeLimitBackend(new CountingWmi(hp, reads), executor, time) { GateContext = gate };
                turnOff = () => hp.Rows["Name='Battery Care Function'"][0]["CurrentValue"] = "100% (off)";
                helped = hp;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
        Assert.True(backend.Detect());
        var intents = new ChargeIntentStore(folder);
        var laptop = new Laptop
        {
            Controller = new ChargeLimitController(backend, new OriginalStateStore(folder), intents, time, writeLock),
            Time = time, Lock = writeLock, Reads = reads, Intents = intents, TurnOffElsewhere = turnOff, Driver = driver, HelperPlans = plans, Folder = folder, Executor = executor,
        };
        reads.Restart();
        return laptop;
    }

    /// <summary>The state the click starts from, then the read count starts at zero.</summary>
    private static async Task Seed(Laptop laptop, Click click)
    {
        Assert.True((await laptop.Controller.SetLimitAsync(true, 75)).Succeeded);
        // Turning it on: the app knows the user's value, and the laptop reports the limit off.
        if (click is Click.MenuOn or Click.SwitchOn or Click.WelcomeOn or Click.PageOn) laptop.TurnOffElsewhere();
        if (click == Click.TurnOffWithoutOriginals) File.Delete(Path.Combine(laptop.Folder, OriginalStateStore.FileName));
        if (click == Click.StopTopUp)
            Assert.True((await laptop.Controller.StartTopUpAsync(TimeSpan.FromHours(1))).Succeeded);
        laptop.Reads.Restart();
    }

    private static Task<ChargeActionResult> Run(Laptop laptop, Click click)
    {
        ChargeLimitController c = laptop.Controller;
        long number = c.IssueChange();
        return click switch
        {
            Click.MenuOn => ChargeClicks.TrayMenu(c, number, sawOn: false),
            Click.SwitchOn => ChargeClicks.TraySwitch(c, number, on: true),
            Click.WelcomeOn => ChargeClicks.WelcomeTurnOn(c, number, 75),
            Click.PageOn => c.SetLimitAsync(true, 75, change: number),
            Click.MenuOff => ChargeClicks.TrayMenu(c, number, sawOn: true),
            Click.PageOff => c.SetLimitAsync(false, change: number),
            Click.Restore => c.RestoreDefaultsAsync(change: number),
            Click.TurnOffWithoutOriginals => c.TurnOffWithoutOriginalsAsync(change: number),
            Click.TopUp => c.StartTopUpAsync(TimeSpan.FromHours(1), change: number),
            _ => c.EndTopUpAsync(change: number),
        };
    }

    private static void AssertIntentIsBack(ChargeIntent? before, ChargeIntent? after, string step)
    {
        // Without an intent before the click the app is back to managing nothing.
        if (before is null) Assert.True(after is null or { Managed: false, LimitOn: false }, step + ": the intent stayed changed");
        else Assert.Equal(before, after);
    }

    public static TheoryData<Kind, Click> AllClicks()
    {
        var data = new TheoryData<Kind, Click>();
        foreach (Click click in Enum.GetValues<Click>())
        {
            // The simulated laptop does not count a restore as a limit write; it has its own test below.
            if (click != Click.Restore) data.Add(Kind.Simulated, click);
            data.Add(Kind.Lenovo, click);
        }
        // The Dell and HP backends write only through the administrator helper: no top-up there.
        foreach (Kind kind in new[] { Kind.Dell, Kind.Hp })
            foreach (Click click in Enum.GetValues<Click>())
                if (click is not (Click.TopUp or Click.StopTopUp)) data.Add(kind, click);
        return data;
    }

    /// <summary>
    /// Red before the fix: the backend reads the laptop once more before it writes, after the last check of the click's
    /// age, so a read that hung there ended in a write long after the click. Mutation red: check before that read only.
    /// </summary>
    [Theory]
    [MemberData(nameof(AllClicks))]
    public async Task Whichever_read_hangs_past_the_clicks_time_nothing_is_written_and_the_intent_is_as_before(Kind kind, Click click)
    {
        Laptop prompt = Create(kind);
        await Seed(prompt, click);
        await Run(prompt, click);
        int reads = prompt.Reads.BeforeFirstWrite;
        Assert.True(reads > 0, "the laptop is read before it is written");
        Assert.Equal(1, prompt.Reads.Writes);

        for (int hangAt = 1; hangAt <= reads; hangAt++)
        {
            Laptop laptop = Create(kind);
            await Seed(laptop, click);
            ChargeIntent? before = laptop.Controller.LoadIntent();
            laptop.HangLongAt(hangAt);

            ChargeActionResult result = await Run(laptop, click);

            string step = $"read {hangAt} of {reads} hung";
            Assert.True(laptop.Reads.Writes == 0, step + ": the laptop was written");
            Assert.True(result.Status == ChargeActionStatus.ClickExpired, $"{step}: {result.Status} ({result.Message})");
            Assert.True(result.NotAttempted, step);
            AssertIntentIsBack(before, laptop.Controller.LoadIntent(), step);
        }
    }

    /// <summary>
    /// The helper answered that its own checks took too long (it wrote nothing): the same as a click that came too late,
    /// with the intent from before it. Mutation red: treat "expired" as a plain failure.
    /// </summary>
    [Theory]
    [InlineData(Kind.Dell, Click.PageOn)]
    [InlineData(Kind.Dell, Click.PageOff)]
    [InlineData(Kind.Hp, Click.PageOn)]
    [InlineData(Kind.Hp, Click.Restore)]
    [InlineData(Kind.Hp, Click.TurnOffWithoutOriginals)]
    public async Task A_helper_that_came_too_late_counts_as_an_expired_click(Kind kind, Click click)
    {
        Laptop laptop = Create(kind);
        await Seed(laptop, click);
        ChargeIntent? before = laptop.Controller.LoadIntent();
        laptop.Executor.Result = new BatteryWritePlanResult { Ok = false, WritesAttempted = false, Expired = true, Message = "late" };

        ChargeActionResult result = await Run(laptop, click);

        // Its own cause: up to two minutes for the approval, not the seconds a click is good for.
        Assert.DoesNotContain("seconds of the click", result.Message, StringComparison.Ordinal);
        Assert.Equal("HelperExpired", result.Status.ToString());
        Assert.Equal("HelperExpired", ChargeResultNotices.For(result).ToString());
        Assert.True(result.NotAttempted);
        AssertIntentIsBack(before, laptop.Controller.LoadIntent(), "expired");
        Assert.Equal(0, laptop.Reads.Writes);
    }

    /// <summary>Every plan that goes to the helper carries its deadline: the approval time, the helper's own checks and the clock allowance.</summary>
    [Fact]
    public async Task Every_plan_handed_to_the_helper_has_a_deadline()
    {
        Laptop laptop = Create(Kind.Dell);
        await Seed(laptop, Click.PageOff);
        await Run(laptop, Click.PageOff);
        Assert.Equal(2, laptop.HelperPlans.Count);
        TimeSpan allowed = BatteryWritePlan.ApprovalTime + BatteryWritePlan.HelperCheckTime + BatteryWritePlan.ClockSkew;
        Assert.All(laptop.HelperPlans, p => Assert.Equal((laptop.Time.Now + allowed).ToUnixTimeMilliseconds(), p.DeadlineUnixMs));
        Assert.All(laptop.HelperPlans, p => Assert.Equal(20_000, p.MaxCheckMs));
    }

    /// <summary>Red before the fix: the driver's answer "access denied" came late, and the old click still went to the administrator helper.</summary>
    [Fact]
    public async Task A_click_that_is_too_old_when_the_driver_refuses_is_not_handed_to_the_administrator_helper()
    {
        Laptop laptop = Create(Kind.Lenovo);
        laptop.Driver!.DenyWrites = true;
        laptop.Driver.OnWriteCall = () => laptop.Time.Now += ChargeWriteLock.ClickValidFor + TimeSpan.FromSeconds(1);

        ChargeActionResult result = await Run(laptop, Click.MenuOn);

        Assert.Equal(ChargeActionStatus.ClickExpired, result.Status);
        Assert.Empty(laptop.HelperPlans);
        AssertIntentIsBack(null, laptop.Controller.LoadIntent(), "helper");

        // A click still in time does reach the helper.
        laptop.Driver.OnWriteCall = null;
        await Run(laptop, Click.MenuOn);
        Assert.Single(laptop.HelperPlans);
    }

    /// <summary>Red before the fix: a newer click during the backend's own read did not stop the older one.</summary>
    [Fact]
    public async Task A_newer_click_during_the_last_read_stops_the_older_one()
    {
        Laptop prompt = Create(Kind.Lenovo);
        await Run(prompt, Click.MenuOn);
        Laptop laptop = Create(Kind.Lenovo);
        laptop.Reads.HangAt = prompt.Reads.BeforeFirstWrite;
        laptop.Reads.OnHang = () => laptop.Controller.IssueChange();

        ChargeActionResult result = await Run(laptop, Click.MenuOn);

        Assert.Equal(ChargeActionStatus.Superseded, result.Status);
        Assert.Equal(0, laptop.Reads.Writes);
        AssertIntentIsBack(null, laptop.Controller.LoadIntent(), "superseded");
    }

    /// <summary>
    /// Start, wake and exit put the app's own limit back without a click, so nothing expires: also after an old click, and
    /// whichever read is slow. Mutation red: treat work without a click as too old.
    /// </summary>
    [Theory]
    [InlineData(Kind.Simulated, ReapplyReason.Startup)]
    [InlineData(Kind.Simulated, ReapplyReason.Resume)]
    [InlineData(Kind.Simulated, ReapplyReason.Exit)]
    [InlineData(Kind.Lenovo, ReapplyReason.Startup)]
    [InlineData(Kind.Lenovo, ReapplyReason.Resume)]
    [InlineData(Kind.Lenovo, ReapplyReason.Exit)]
    public async Task Work_without_a_click_never_expires_and_still_writes(Kind kind, ReapplyReason reason)
    {
        int reads = 1;
        for (int hangAt = 0; hangAt <= reads; hangAt++)
        {
            Laptop laptop = Create(kind);
            laptop.Controller.IssueChange();
            Assert.True((await laptop.Controller.SetLimitAsync(true, 75)).Succeeded);
            laptop.TurnOffElsewhere();
            Assert.True(laptop.Intents.TrySave(laptop.Controller.LoadIntent()! with { NeedsReapply = true }));
            laptop.Time.Now += TimeSpan.FromHours(1);
            laptop.Reads.Restart();
            if (hangAt > 0) laptop.HangLongAt(hangAt);

            ChargeActionResult result = await laptop.Controller.ReapplyAsync(reason);

            Assert.True(result.Status == ChargeActionStatus.Applied, $"read {hangAt} hung: {result.Status} ({result.Message})");
            Assert.Equal(1, laptop.Reads.Writes);
            Assert.False(laptop.Controller.LoadIntent()!.NeedsReapply);
            reads = Math.Max(reads, laptop.Reads.BeforeFirstWrite);
        }
        Assert.True(reads > 1);
    }

    /// <summary>
    /// Red before the fix: the simulated laptop wrote without reading first, so a check run could not show the real order,
    /// and its log took the time before the last read of a real laptop. The write counts as started after that read.
    /// </summary>
    [Fact]
    public async Task The_simulated_laptop_reads_first_and_its_write_counts_as_started_after_that_read()
    {
        var time = new ManualTime();
        var writeLock = new ChargeWriteLock(time);
        var battery = new FakeBattery(time);
        var order = new List<string>();
        TimeSpan? age = null;
        battery.Backend.StateReadStarted += () => { order.Add("read"); time.Now += TimeSpan.FromSeconds(3); };
        battery.Backend.LimitWriteStarted += _ => { order.Add("write"); age = writeLock.SinceNewestClick; };
        writeLock.IssueChange();

        Assert.True((await battery.Backend.ApplyAsync(new ChargeLimitRequest { Limit = 75 })).Success);

        Assert.Equal(new[] { "read", "write" }, order.Take(2));
        Assert.Equal(TimeSpan.FromSeconds(3), age);
        Assert.Equal(75, battery.Limit);
    }

    [Fact]
    public async Task The_simulated_restore_writes_nothing_when_its_own_read_hung_past_the_clicks_time()
    {
        Laptop laptop = Create(Kind.Simulated);
        await Seed(laptop, Click.Restore);
        ChargeIntent? before = laptop.Controller.LoadIntent();
        var backend = (FakeChargeLimitBackend)laptop.Controller.Backend;
        int writes = backend.WriteCount;
        // The first read of this restore is the one the backend makes itself.
        laptop.HangLongAt(1);

        ChargeActionResult result = await Run(laptop, Click.Restore);

        Assert.Equal(ChargeActionStatus.ClickExpired, result.Status);
        Assert.Equal(writes, backend.WriteCount);
        Assert.Equal(75, backend.GetState().Limit);
        Assert.Equal(before, laptop.Controller.LoadIntent());

        laptop.Reads.HangAt = null;
        Assert.True((await Run(laptop, Click.Restore)).Succeeded);
        Assert.Equal(100, backend.GetState().Limit);
    }
}
