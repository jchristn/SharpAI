namespace Test.Xunit
{
    using System;
    using System.IO;
    using System.Reflection;
    using System.Threading;
    using System.Threading.Tasks;
    using SharpAI.Engines;
    using SharpAI.Services;
    using SyslogLogging;
    using Xunit;

    /// <summary>Per-model keep_alive overrides in <see cref="ModelEngineService"/> (global keep-alive disabled).</summary>
    public sealed class KeepAliveEngineTests : IDisposable
    {
        private readonly string _Directory = Path.Combine(Path.GetTempPath(), "sharpai-keepalive-" + Guid.NewGuid());
        public KeepAliveEngineTests() { Directory.CreateDirectory(_Directory); }
        public void Dispose() { Directory.Delete(_Directory, true); }
        private string Model() { string path = Path.Combine(_Directory, Guid.NewGuid() + ".gguf"); File.WriteAllBytes(path, GgufFixture.Create()); return path; }
        private static ModelEngineService Service() { return new ModelEngineService(new LoggingModule(), path => Task.FromResult(new LlamaSharpEngine())); }
        private static void SetActive(LlamaSharpEngine engine, int count)
        {
            FieldInfo field = typeof(LlamaSharpEngine).GetField("_ActiveGenerations", BindingFlags.Instance | BindingFlags.NonPublic)!;
            field.SetValue(engine, count);
        }

        [Fact]
        public async Task ZeroUnloadsWhenRequestFinishes()
        {
            using ModelEngineService service = Service();
            string path = Model();
            LlamaSharpEngine engine = await service.GetByModelFileAsync(path);
            if (service.KeepAliveSeconds == 0) Assert.Null(service.SweepPeriod);
            Assert.True(service.ApplyKeepAlive(path, TimeSpan.Zero));
            Assert.True(engine.IsDisposed);
            Assert.Empty(service.GetLoadedModelPaths());
        }

        [Fact]
        public async Task ZeroDefersWhileGenerationIsActiveThenSweepUnloads()
        {
            using ModelEngineService service = Service();
            string path = Model();
            LlamaSharpEngine engine = await service.GetByModelFileAsync(path);
            SetActive(engine, 1);
            Assert.False(service.ApplyKeepAlive(path, TimeSpan.Zero));
            Assert.False(engine.IsDisposed);
            Assert.NotNull(service.SweepPeriod);
            service.SweepIdle(DateTime.UtcNow.AddMinutes(1));
            Assert.False(engine.IsDisposed);
            SetActive(engine, 0);
            service.SweepIdle(DateTime.UtcNow);
            Assert.True(engine.IsDisposed);
            Assert.Null(service.GetExpiryUtc(path));
        }

        [Fact]
        public async Task NegativeNeverEvicts()
        {
            using ModelEngineService service = Service();
            string path = Model();
            LlamaSharpEngine engine = await service.GetByModelFileAsync(path);
            Assert.False(service.ApplyKeepAlive(path, Timeout.InfiniteTimeSpan));
            Assert.Null(service.GetExpiryUtc(path));
            Assert.Null(service.GetEffectiveKeepAlive(path));
            service.SweepIdle(DateTime.UtcNow.AddYears(10));
            Assert.False(engine.IsDisposed);
        }

        [Fact]
        public async Task PositiveEvictsAfterIdleDurationAndRunsSweepWithoutGlobalSetting()
        {
            using ModelEngineService service = Service();
            string path = Model();
            LlamaSharpEngine engine = await service.GetByModelFileAsync(path);
            if (service.KeepAliveSeconds == 0) Assert.Null(service.GetExpiryUtc(path));
            DateTime before = DateTime.UtcNow;
            Assert.False(service.ApplyKeepAlive(path, TimeSpan.FromMinutes(5)));
            if (service.KeepAliveSeconds == 0 || service.KeepAliveSeconds >= 30) Assert.Equal(TimeSpan.FromSeconds(30), service.SweepPeriod);
            DateTime? expiry = service.GetExpiryUtc(path);
            Assert.NotNull(expiry);
            Assert.InRange(expiry!.Value, before.AddMinutes(5), DateTime.UtcNow.AddMinutes(5));
            service.SweepIdle(DateTime.UtcNow.AddMinutes(4));
            Assert.False(engine.IsDisposed);
            service.SweepIdle(DateTime.UtcNow.AddMinutes(6));
            Assert.True(engine.IsDisposed);
            if (service.KeepAliveSeconds == 0) Assert.Null(service.SweepPeriod);
        }

        [Fact]
        public async Task NullKeepsOverrideAndUnloadForgetsIt()
        {
            using ModelEngineService service = Service();
            string path = Model();
            await service.GetByModelFileAsync(path);
            service.ApplyKeepAlive(path, TimeSpan.FromSeconds(10));
            service.ApplyKeepAlive(path, null);
            Assert.Equal(TimeSpan.FromSeconds(10), service.GetEffectiveKeepAlive(path));
            if (service.KeepAliveSeconds == 0 || service.KeepAliveSeconds >= 10) Assert.Equal(TimeSpan.FromSeconds(10), service.SweepPeriod);
            Assert.True(service.UnloadModel(path));
            Assert.Equal(service.KeepAliveSeconds > 0 ? TimeSpan.FromSeconds(service.KeepAliveSeconds) : null, service.GetEffectiveKeepAlive(path));
        }

        [Fact]
        public void NotLoadedIsIgnored()
        {
            using ModelEngineService service = Service();
            string path = Model();
            Assert.False(service.ApplyKeepAlive(path, TimeSpan.Zero));
            Assert.Null(service.GetExpiryUtc(path));
            Assert.Throws<ArgumentNullException>(() => service.ApplyKeepAlive(null!, null));
        }
    }
}
