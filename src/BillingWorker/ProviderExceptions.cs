using ServiceDefaults;

namespace BillingWorker;

/// <summary>The provider did not take the request, so nothing was charged.</summary>
public sealed class ProviderUnavailableException(string message, Exception? inner = null)
    : TransientException(message, inner);

/// <summary>
/// The request left and no answer came back. That is not a failed charge, it is one nobody knows
/// the result of: the customer may have paid. Asking again with the same key is the way to find out.
/// </summary>
public sealed class ChargeOutcomeUnknownException(string message, Exception? inner = null)
    : TransientException(message, inner);

/// <summary>The provider answered something this version does not understand. Asking again gets the same answer.</summary>
public sealed class UnexpectedProviderAnswerException(string message, Exception? inner = null)
    : Exception(message, inner)
{
    public override Exception GetBaseException() => this;
}
