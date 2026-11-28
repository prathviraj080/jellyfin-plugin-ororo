namespace Ororo.Client.Errors;

/// <summary>Base class for Ororo API failures. Messages never contain secrets.</summary>
public abstract class OroroException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="OroroException"/> class.</summary>
    /// <param name="message">A redacted message.</param>
    /// <param name="inner">Optional inner exception.</param>
    protected OroroException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

/// <summary>HTTP 401: not logged in or wrong login.</summary>
public sealed class OroroAuthException : OroroException
{
    /// <summary>Initializes a new instance of the <see cref="OroroAuthException"/> class.</summary>
    public OroroAuthException()
        : base("Ororo login failed (HTTP 401). Check the email and password.")
    {
    }
}

/// <summary>HTTP 402: free-tier daily limit reached, or the plan doesn't allow this.</summary>
public sealed class OroroQuotaException : OroroException
{
    /// <summary>Initializes a new instance of the <see cref="OroroQuotaException"/> class.</summary>
    public OroroQuotaException()
        : base("Ororo refused with HTTP 402: the account looks like a free plan or its daily quota is used up. This plugin needs a paid Ororo plan.")
    {
    }
}

/// <summary>HTTP 404: unknown path or id.</summary>
public sealed class OroroNotFoundException : OroroException
{
    /// <summary>Initializes a new instance of the <see cref="OroroNotFoundException"/> class.</summary>
    /// <param name="path">The API path (no secrets).</param>
    public OroroNotFoundException(string path)
        : base($"Ororo returned 404 for {path}.")
    {
        Path = path;
    }

    /// <summary>Gets the API path.</summary>
    public string Path { get; }
}

/// <summary>Network failure, timeout or 5xx/429 after retries.</summary>
public sealed class OroroUnavailableException : OroroException
{
    /// <summary>Initializes a new instance of the <see cref="OroroUnavailableException"/> class.</summary>
    /// <param name="message">A redacted message.</param>
    /// <param name="inner">Optional inner exception.</param>
    public OroroUnavailableException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}
