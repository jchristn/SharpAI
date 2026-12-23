namespace Test.Xunit
{
    using System.Collections.Generic;
    using SharpAI.Classes.Runtime;
    using Xunit;

    /// <summary>Native error messages survive disabled native logging so load failures can explain themselves.</summary>
    public sealed class NativeErrorLogTests
    {
        /// <summary>Only messages after the marker are returned, trimmed, and blank messages are ignored.</summary>
        [Fact]
        public void SinceReturnsOnlyNewerMessages()
        {
            NativeErrorLog.Record("older failure");
            long marker = NativeErrorLog.Current;
            NativeErrorLog.Record("llama_model_load: error loading model: unknown model architecture: 'qwen4exp'\n");
            NativeErrorLog.Record("   ");
            List<string> messages = NativeErrorLog.Since(marker);
            Assert.Equal(new[] { "llama_model_load: error loading model: unknown model architecture: 'qwen4exp'" }, messages);
        }

        /// <summary>The log retains at most its capacity.</summary>
        [Fact]
        public void CapacityIsBounded()
        {
            long marker = NativeErrorLog.Current;
            for (int i = 0; i < NativeErrorLog.Capacity + 10; i++) NativeErrorLog.Record("message " + i);
            List<string> messages = NativeErrorLog.Since(marker);
            Assert.True(messages.Count <= NativeErrorLog.Capacity);
            Assert.Equal("message " + (NativeErrorLog.Capacity + 9), messages[messages.Count - 1]);
        }
    }
}
