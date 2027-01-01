namespace PaymentSimulator;

public enum Scenario
{
    Normal,

    /// <summary>Charges, and answers 200 in a shape the client does not know. Retrying will not help.</summary>
    ContractChanged,

    /// <summary>Answers 503 and charges nothing. Passes by itself.</summary>
    Offline,

    /// <summary>Charges, then drops the connection before answering, once per key.</summary>
    LostAnswer
}
