using Microsoft.Extensions.Logging.Abstractions;
using NitroCustom.Core.Hardware;
using NitroCustom.Core.Ipc;
using NitroCustom.Service;
using Xunit;

namespace NitroCustom.Core.Tests;

/// <summary>Optimal = firmware Balanced + CPU boost only when the load needs it. The user's boost setting must always come back.</summary>
public sealed class OptimalProfileTests : IDisposable
{
    private static readonly ModelInfo Verified = new("Acer", "Nitro ANV16S-41", "V1.12");
    private static readonly ModelInfo Unverified = new("Acer", "Nitro ANV16-71", "V1.00");
    private static readonly CpuBoostState User = new(Guid.NewGuid(), 2, 3);

    private sealed class FakeWmi : IAcerWmi
    {
        public byte Profile = (byte)ThermalProfile.Performance;
        public readonly List<byte> Sent = [];

        public ulong Get(string method, uint input) => (method, input) switch
        {
            (AcerProtocol.GetMisc, AcerProtocol.MiscSupportedProfiles) => 0x7300,
            (AcerProtocol.GetMisc, AcerProtocol.MiscPlatformProfile) => (ulong)Profile << 8,
            _ => 0x1,
        };

        public uint Set(string method, ulong input)
        {
            Profile = (byte)(input >> 8);
            Sent.Add(Profile);
            return 0;
        }

        public (byte[] Output, byte Return) GetBytes(string method, uint input) => (new byte[15], 0);
        public uint SetBytes(string method, byte[] input) => 0;
    }

    private sealed class FakeDevice : ILightingDevice
    {
        public byte[] GetFeature(byte reportId) => new byte[16];
        public void SetFeature(byte[] report) { }
    }

    private sealed class FakePower : IWindowsPower
    {
        public readonly Dictionary<Guid, CpuBoostState> Schemes = new() { [User.Scheme] = User };
        public Guid Active = User.Scheme;
        public bool FailOff;
        public int Writes;

        public Guid Mode = WindowsPowerMode.BestPerformance;

        public Guid GetMode() => Mode;
        public uint SetMode(Guid mode) { Mode = mode; return 0; }
        public CpuBoostState ReadBoost() => Schemes[Active];

        public void WriteBoost(CpuBoostState state)
        {
            if (FailOff && state.Ac == 0) throw new InvalidOperationException("denied");
            Writes++;
            Schemes[state.Scheme] = state;
        }
    }

    private sealed class FakeLoad : ISystemLoad
    {
        public LoadSample Next = new(90, 50);
        public int Reads;

        public bool OnMains { get; set; } = true;
        public LoadSample? Read() { Reads++; return Next; }
    }

    private static readonly LoadSample CpuLimited = new(60, 95);

    private void Poll(NitroService service, LoadSample load)
    {
        _load.Next = load;
        for (var i = 0; i < 10; i++) service.PollBoost();
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nitrocustom-test-" + Guid.NewGuid().ToString("N"));
    private readonly FakeWmi _wmi = new();
    private readonly FakePower _power = new();
    private readonly FakeLoad _load = new();

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private SettingsStore NewStore() => new(NullLogger<SettingsStore>.Instance, _dir);

    private NitroService NewService(SettingsStore store, ModelInfo? model = null) =>
        new(new NitroController(_wmi), new LightingController(new FakeDevice()), store, new EventHub(), model ?? Verified,
            NullLogger<NitroService>.Instance, _power, _load);

    [Fact]
    public void SendsBalancedToTheFirmwareAndTurnsTheBoostOff()
    {
        var store = NewStore();
        var service = NewService(store);

        Assert.Equal(ThermalProfile.Optimal, service.SetProfile(ThermalProfile.Optimal));

        Assert.Equal([(byte)ThermalProfile.Balanced], _wmi.Sent);
        Assert.Equal(User.Off(), _power.ReadBoost());
        Assert.Equal(WindowsPowerMode.Balanced, _power.Mode);
        Assert.Equal(User, store.Current.SavedBoost);
        service.PollProfile();
        var state = service.GetState();
        Assert.Equal(ThermalProfile.Optimal, state.Profile);
        Assert.Contains(ThermalProfile.Optimal, state.SupportedProfiles);
    }

    [Theory]
    [InlineData(ThermalProfile.Balanced)]
    [InlineData(ThermalProfile.Performance)]
    public void AnotherProfileRestoresTheBoost(ThermalProfile next)
    {
        var store = NewStore();
        var service = NewService(store);
        service.SetProfile(ThermalProfile.Optimal);

        service.SetProfile(next);

        Assert.Equal(User, _power.ReadBoost());
        Assert.Null(store.Current.SavedBoost);
        Assert.Equal(next, service.GetState().Profile);
    }

    [Fact]
    public void ProfileChangedOutsideRestoresTheBoost()
    {
        var service = NewService(NewStore());
        service.SetProfile(ThermalProfile.Optimal);

        _wmi.Profile = (byte)ThermalProfile.Turbo;
        service.PollProfile();

        Assert.Equal(User, _power.ReadBoost());
        Assert.Equal(ThermalProfile.Turbo, service.GetState().Profile);
    }

    [Fact]
    public void RestartKeepsTheOriginalBoostValue()
    {
        NewService(NewStore()).SetProfile(ThermalProfile.Optimal);

        // The first service died without cleaning up: boost is still off, the saved value is in the file.
        var store = NewStore();
        var service = NewService(store);
        service.ApplySaved("startup");
        Assert.Equal(ThermalProfile.Optimal, service.GetState().Profile);
        Assert.Equal(User, store.Current.SavedBoost);

        service.ReleaseBoost(); // normal stop
        Assert.Equal(User, _power.ReadBoost());
        Assert.Equal(ThermalProfile.Optimal, store.Current.Profile); // comes back at the next start
    }

    [Fact]
    public void ChangingThePowerSchemeRestoresTheOldOne()
    {
        var service = NewService(NewStore());
        service.SetProfile(ThermalProfile.Optimal);
        var other = new CpuBoostState(Guid.NewGuid(), 1, 1);
        _power.Schemes[other.Scheme] = other;
        _power.Active = other.Scheme;

        service.SetProfile(ThermalProfile.Optimal);
        Assert.Equal(User, _power.Schemes[User.Scheme]);
        Assert.Equal(other.Off(), _power.ReadBoost());

        service.SetProfile(ThermalProfile.Balanced);
        Assert.Equal(other, _power.ReadBoost());
    }

    [Fact]
    public void FailureIsReportedAndLeavesBalanced()
    {
        _power.FailOff = true;
        var store = NewStore();
        var service = NewService(store);

        Assert.Throws<IpcException>(() => service.SetProfile(ThermalProfile.Optimal));

        Assert.Equal(ThermalProfile.Balanced, service.GetState().Profile);
        Assert.Equal(User, _power.ReadBoost());
        Assert.Null(store.Current.SavedBoost);
        Assert.Null(store.Current.Profile);
    }

    [Fact]
    public void BoostFollowsTheLoadOnMainsOnly()
    {
        var store = NewStore();
        var service = NewService(store);
        service.SetProfile(ThermalProfile.Optimal);

        Poll(service, new(90, 50));
        Assert.Equal(User.Off(), _power.ReadBoost());

        Poll(service, CpuLimited);
        Assert.Equal(User with { Dc = 0 }, _power.ReadBoost());
        Assert.Equal(User, store.Current.SavedBoost);
        Assert.Equal(ThermalProfile.Optimal, service.GetState().Profile);

        _load.OnMains = false;
        var reads = _load.Reads;
        Poll(service, CpuLimited);
        Assert.Equal(User.Off(), _power.ReadBoost());
        Assert.Equal(reads, _load.Reads);
    }

    [Fact]
    public void BoostTurnedOnByLoadStillComesBackAsTheUserSetIt()
    {
        var store = NewStore();
        var service = NewService(store);
        service.SetProfile(ThermalProfile.Optimal);
        Poll(service, CpuLimited);

        // Killed here: the next start must not mistake our value for the user's.
        store = NewStore();
        service = NewService(store);
        service.ApplySaved("startup");
        Assert.Equal(User.Off(), _power.ReadBoost());
        Assert.Equal(User, store.Current.SavedBoost);

        Poll(service, CpuLimited);
        service.SetProfile(ThermalProfile.Performance);
        Assert.Equal(User, _power.ReadBoost());
    }

    [Fact]
    public void LoadIsIgnoredOutsideOptimalAndWithoutConsent()
    {
        var service = NewService(NewStore());
        service.SetProfile(ThermalProfile.Balanced);
        Poll(service, CpuLimited);

        var store = NewStore();
        store.Update(s => s with { Profile = ThermalProfile.Optimal });
        service = NewService(store, Unverified);
        service.ApplySaved("startup");
        Poll(service, CpuLimited);

        Assert.Equal(0, _load.Reads);
        Assert.Equal(0, _power.Writes);
    }

    [Fact]
    public void ModeKeyCyclesThroughOptimal()
    {
        _wmi.Profile = (byte)ThermalProfile.Balanced;
        var service = NewService(NewStore());

        Assert.Equal(ThermalProfile.Optimal, service.CycleProfile());
        Assert.Equal(ThermalProfile.Performance, service.CycleProfile());
        Assert.Equal(User, _power.ReadBoost());
    }

    [Fact]
    public void UnverifiedModelDoesNotTouchTheBoostWithoutConsent()
    {
        var store = NewStore();
        store.Update(s => s with { Profile = ThermalProfile.Optimal });
        var service = NewService(store, Unverified);

        Assert.Throws<IpcException>(() => service.SetProfile(ThermalProfile.Optimal));
        service.ApplySaved("startup");
        Assert.Equal(0, _power.Writes);
        Assert.Empty(_wmi.Sent);

        service.SetUnverifiedConsent(true);
        service.SetProfile(ThermalProfile.Optimal);
        service.SetUnverifiedConsent(false);
        Assert.Equal(User, _power.ReadBoost());
    }

    [Fact]
    public void OldSettingsGetTheNewProfileButKeepTheUsersChoices()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "settings.json"), """
            { "profile": "Performance", "cycleOrder": ["Quiet", "Balanced", "Performance", "Turbo"], "modeKeyColors": { "Turbo": "#123456" } }
            """);
        var settings = NewStore().Current;

        Assert.Equal(new ServiceSettings().CycleOrder, settings.CycleOrder);
        Assert.Equal("#123456", settings.ModeKeyColors[ThermalProfile.Turbo]);
        Assert.True(settings.ModeKeyColors.ContainsKey(ThermalProfile.Optimal));
        Assert.Equal(ThermalProfile.Performance, settings.Profile);

        var custom = new ServiceSettings { CycleOrder = [ThermalProfile.Eco, ThermalProfile.Turbo], ModeKeyColors = new Dictionary<ThermalProfile, string>() };
        Assert.Equal([ThermalProfile.Eco, ThermalProfile.Turbo], custom.Upgraded().CycleOrder);
    }

    [Fact]
    public void FirmwareLayerNeverAcceptsOptimal()
    {
        Assert.DoesNotContain(ThermalProfile.Optimal, AcerProtocol.DecodeSupportedProfiles(0xFF));
        Assert.Throws<AcerWmiException>(() => new NitroController(_wmi).SetProfile(ThermalProfile.Optimal));
        Assert.Empty(_wmi.Sent);
        _wmi.Profile = (byte)ThermalProfile.Optimal;
        Assert.Throws<AcerWmiException>(() => new NitroController(_wmi).GetProfile());
    }
}
