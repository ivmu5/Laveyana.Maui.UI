namespace Laveyana.Maui.UI.Core;

/// <summary>Validates options before they are applied to a subsystem.</summary>
public static class UiConfiguration
{
    /// <summary>Returns the options after all validation rules succeed.</summary>
    /// <param name="options">The proposed options.</param>
    /// <param name="validate">A function that returns all errors for <paramref name="options"/>.</param>
    /// <exception cref="ArgumentNullException">The options or validator is null.</exception>
    /// <exception cref="InvalidOperationException">The validator returns a null sequence or error.</exception>
    /// <exception cref="UiConfigurationException">The validator reports one or more errors.</exception>
    public static T Validate<T>(T options, Func<T, IEnumerable<UiError>> validate) where T : notnull
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(validate);
        var errors = (validate(options) ?? throw new InvalidOperationException("The validator returned a null sequence.")).ToArray();
        if (errors.Length == 0) return options;
        if (errors.Any(static error => error is null))
            throw new InvalidOperationException("The validator returned a null error.");
        throw new UiConfigurationException(typeof(T).Name, errors);
    }
}

/// <summary>Reports the validation errors that prevented applying a configuration.</summary>
public sealed class UiConfigurationException : InvalidOperationException
{
    internal UiConfigurationException(string optionsName, UiError[] errors)
        : base($"Invalid {optionsName}: {string.Join("; ", errors.Select(static error => $"{error.Code}: {error.Message}"))}") =>
        Errors = Array.AsReadOnly(errors);

    /// <summary>Gets a read-only snapshot of all validation errors.</summary>
    public IReadOnlyList<UiError> Errors { get; }
}
