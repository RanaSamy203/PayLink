using PayLink.Billers.Contracts;

namespace PayLink.Billers.ElectroCo;

/// <summary>Everything that differs between ElectroCo API v1 and v2 lives behind this interface.</summary>
internal interface IElectroCoProtocol
{
    HttpRequestMessage BuildInquiry(string meterNumber);
    HttpRequestMessage BuildPay(BillerPaymentRequest request);
    HttpRequestMessage BuildStatus(string paymentReference);
    BillInquiryResult ParseInquiry(string body);
    BillerPaymentResult ParsePay(string body);
}
