using ServiceDefaults;

namespace BillingWorker;

/// <summary>The provider did not take this request. An earlier attempt may still have charged.</summary>
public sealed class ProviderUnavailableException(string message, Exception? inner = null)
    : TransientException(message, inner);

/// <summary>
/// No answer came back, and the request may have got there. The customer may or may not have paid,
/// and asking again with the same key is the way to find out.
/// </summary>
public sealed class ChargeOutcomeUnknownException(string message, Exception? inner = null)
    : TransientException(message, inner);

/// <summary>The provider answered something this version does not understand. Asking again gets the same answer.</summary>
public sealed class UnexpectedProviderAnswerException(string message, Exception? inner = null)
    : Exception(message, inner)
{
    public override Exception GetBaseException() => this;
}
