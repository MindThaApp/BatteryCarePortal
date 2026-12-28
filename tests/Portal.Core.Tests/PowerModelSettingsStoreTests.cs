using Portal.Core.Power;
using Xunit;

namespace Portal.Core.Tests;

public sealed class PowerModelSettingsStoreTests
{
    [Fact]
    public void InMemoryStore_DefaultsToNormalizedSettingsAndTracksSaveCount()
    {
        var store = new InMemoryPowerModelSettingsStore();
        PowerModelSettings loaded = store.Load();

        Assert.Equal(750, loaded.PsuRatedWatts);
        Assert.Equal(EightyPlusLevel.Gold, loaded.PsuLevel);
        Assert.True(loaded.AutoCalibrate);
        Assert.Equal(0, store.SaveCount);

        store.Save(new PowerModelSettings { PsuRatedWatts = 50, PsuLevel = (EightyPlusLevel)999 });
        Assert.Equal(1, store.SaveCount);

        PowerModelSettings after = store.Load();
        Assert.Equal(PowerModelSettings.MinPsuWatts, after.PsuRatedWatts);
        Assert.Equal(EightyPlusLevel.Gold, after.PsuLevel);
    }

    [Fact]
    public void InMemoryStore_ClonesOnLoadAndSave()
    {
        var input = new PowerModelSettings
        {
            PsuRatedWatts = 850,
            Calibration = new PowerCalibration { Scale = 1.1, BaselineOffsetW = 5, Samples = 3 },
        };
        var store = new InMemoryPowerModelSettingsStore();
        store.Save(input);

        // Mutating the saved input must not affect the stored copy.
        input.PsuRatedWatts = 1200;
        input.Calibration.Scale = 1.5;

        PowerModelSettings firstLoad = store.Load();
        Assert.Equal(850, firstLoad.PsuRatedWatts);
        Assert.Equal(1.1, firstLoad.Calibration.Scale);

        // Mutating a loaded copy must not affect subsequent loads.
        firstLoad.PsuRatedWatts = 1600;
        firstLoad.Calibration.BaselineOffsetW = 20;

        PowerModelSettings secondLoad = store.Load();
        Assert.Equal(850, secondLoad.PsuRatedWatts);
        Assert.Equal(5, secondLoad.Calibration.BaselineOffsetW);
    }

    [Fact]
    public void InMemoryStore_SaveWithNullCalibration_NormalizesInsteadOfThrowing()
    {
        var store = new InMemoryPowerModelSettingsStore();
        var settings = new PowerModelSettings { PsuRatedWatts = 600, Calibration = null! };

        store.Save(settings);

        PowerModelSettings loaded = store.Load();
        Assert.Equal(600, loaded.PsuRatedWatts);
        Assert.NotNull(loaded.Calibration);
        Assert.Equal(1.0, loaded.Calibration.Scale);
        Assert.Equal(0, loaded.Calibration.BaselineOffsetW);
    }

    [Fact]
    public void DelegateStore_LoadNormalizesNullAndReturnsDefaultsOnThrow()
    {
        var nullStore = new DelegatePowerModelSettingsStore(() => null!, _ => { });
        PowerModelSettings fromNull = nullStore.Load();
        Assert.Equal(750, fromNull.PsuRatedWatts);
        Assert.Equal(EightyPlusLevel.Gold, fromNull.PsuLevel);

        var throwingStore = new DelegatePowerModelSettingsStore(
            () => throw new InvalidOperationException("read failed"),
            _ => { });
        PowerModelSettings fromThrow = throwingStore.Load();
        Assert.Equal(750, fromThrow.PsuRatedWatts);
        Assert.Equal(EightyPlusLevel.Gold, fromThrow.PsuLevel);
    }

    [Fact]
    public void DelegateStore_SavePassesNormalizedCloneAndPropagatesExceptions()
    {
        PowerModelSettings? saved = null;
        var store = new DelegatePowerModelSettingsStore(
            () => new PowerModelSettings(),
            s => saved = s);

        var input = new PowerModelSettings
        {
            PsuRatedWatts = 9000,
            Calibration = new PowerCalibration { Scale = double.NaN, BaselineOffsetW = double.PositiveInfinity, Samples = -2 },
        };

        store.Save(input);

        Assert.NotNull(saved);
        Assert.NotSame(input, saved);
        Assert.Equal(PowerModelSettings.MaxPsuWatts, saved!.PsuRatedWatts);
        Assert.Equal(1.0, saved.Calibration.Scale);
        Assert.Equal(0, saved.Calibration.BaselineOffsetW);
        Assert.Equal(0, saved.Calibration.Samples);

        var throwingStore = new DelegatePowerModelSettingsStore(
            () => new PowerModelSettings(),
            _ => throw new IOException("disk full"));

        IOException ex = Assert.Throws<IOException>(() => throwingStore.Save(new PowerModelSettings()));
        Assert.Equal("disk full", ex.Message);
    }
}
