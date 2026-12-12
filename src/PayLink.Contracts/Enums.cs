namespace PayLink.Contracts;

/// <summary>How PayLink talks to a biller (billers.protocol in the ER diagram).</summary>
public enum BillerProtocol
{
    RestJson,
    SoapXml,
    AsyncRest,
    BatchCsv,
}

/// <summary>Kind of service a biller offers (biller_services.category).</summary>
public enum ServiceCategory
{
    Electricity,
    Water,
    Mobile,
    Internet,
}
