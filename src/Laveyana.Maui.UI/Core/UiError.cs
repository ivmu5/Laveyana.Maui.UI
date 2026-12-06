namespace Laveyana.Maui.UI.Core;

/// <summary>Describes a failure with a stable code and a display message.</summary>
public sealed record UiError
{
    /// <summary>Creates an error with a nonblank code and message.</summary>
    /// <exception cref="ArgumentException">The code or message is blank.</exception>
    public UiError(string code, string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        Code = code;
        Message = message;
    }

    /// <summary>Gets the stable code used to identify the failure.</summary>
    public string Code { get; }

    /// <summary>Gets a human-readable description of the failure.</summary>
    public string Message { get; }
}
