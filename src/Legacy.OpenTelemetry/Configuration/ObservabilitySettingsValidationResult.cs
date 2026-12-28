namespace Legacy.OpenTelemetry
{
    using System.Collections.Generic;

    internal sealed class ObservabilitySettingsValidationResult
    {
        public ObservabilitySettingsValidationResult(
            IReadOnlyCollection<string> errors,
            IReadOnlyCollection<string> warnings)
        {
            this.Errors = errors;
            this.Warnings = warnings;
        }

        public IReadOnlyCollection<string> Errors { get; }

        public bool IsValid => this.Errors.Count == 0;

        public IReadOnlyCollection<string> Warnings { get; }

        public ObservabilitySettingsValidationResult WithErrors(IReadOnlyCollection<string> additionalErrors)
        {
            var errors = new List<string>(this.Errors);
            errors.AddRange(additionalErrors);
            return new ObservabilitySettingsValidationResult(errors, this.Warnings);
        }
    }
}
