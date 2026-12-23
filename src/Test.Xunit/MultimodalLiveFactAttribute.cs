namespace Test.Xunit
{
    using System;
    using System.IO;
    using Xunit;

    /// <summary>Opt-in live multimodal test: requires the named environment variables to point at existing files.</summary>
    public sealed class MultimodalLiveFactAttribute : FactAttribute
    {
        public MultimodalLiveFactAttribute(params string[] variables)
        {
            foreach (string variable in variables)
            {
                string? value = Environment.GetEnvironmentVariable(variable);
                if (String.IsNullOrEmpty(value) || !File.Exists(value))
                {
                    Skip = "Live multimodal test; set " + String.Join(", ", variables) + " to existing files (projector beside the model) to run.";
                    return;
                }
            }
        }
    }
}
