import { useEffect, useState } from "react";
import {
  apiRequest,
  formatMoney,
  jsonBody,
  type PaymentDto,
  type ServiceInfo,
} from "../api";
import type { ToastMessage } from "../App";
import { DataTable, EmptyState, Field, Message, PageHeading, Panel, SelectInput, StatusBadge, TextInput } from "../components";

interface InquiryResult {
  isSuccess: boolean;
  inquiryReference: string | null;
  amount: number;
  failureReason: string | null;
}

export function PaymentsScreen({ actorId, notify }: { actorId: string; notify: (text: string, tone?: ToastMessage["tone"]) => void }) {
  const [services, setServices] = useState<ServiceInfo[]>([]);
  const [serviceId, setServiceId] = useState("");
  const [customerId, setCustomerId] = useState("");
  const [billAccountRef, setBillAccountRef] = useState("");
  const [amount, setAmount] = useState("");
  const [inquiryReference, setInquiryReference] = useState("");
  const [inquiry, setInquiry] = useState<InquiryResult | null>(null);
  const [paymentKey, setPaymentKey] = useState("");
  const [payment, setPayment] = useState<PaymentDto | null>(null);
  const [lookupReference, setLookupReference] = useState("");
  const [loadingServices, setLoadingServices] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");

  useEffect(() => {
    let active = true;
    void apiRequest<ServiceInfo[]>("/catalog/services")
      .then((items) => { if (active) setServices(items); })
      .catch((requestError: unknown) => {
        const message = requestError instanceof Error ? requestError.message : "Services could not be loaded.";
        if (active) setError(message);
      })
      .finally(() => { if (active) setLoadingServices(false); });
    return () => { active = false; };
  }, []);

  const selectedService = services.find((service) => service.serviceId === serviceId);

  async function inquire() {
    setBusy(true);
    setError("");
    setInquiry(null);
    try {
      const result = await apiRequest<InquiryResult>("/payments/inquiries", {
        method: "POST",
        body: jsonBody({ serviceId, billAccountRef }),
      }, actorId);
      setInquiry(result);
      if (result.inquiryReference) setInquiryReference(result.inquiryReference);
      if (result.amount > 0) setAmount(String(result.amount));
      if (result.isSuccess) notify("Bill inquiry completed.");
      else setError(result.failureReason || "The biller could not complete this inquiry.");
    } catch (requestError) {
      const message = requestError instanceof Error ? requestError.message : "Bill inquiry failed.";
      setError(message);
      notify(message, "error");
    } finally {
      setBusy(false);
    }
  }

  async function pay(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const key = paymentKey || crypto.randomUUID();
    setPaymentKey(key);
    setBusy(true);
    setError("");
    setPayment(null);
    try {
      const result = await apiRequest<PaymentDto>("/payments", {
        method: "POST",
        body: jsonBody({
          customerId,
          serviceId,
          billAccountRef,
          amount: Number(amount),
          idempotencyKey: key,
          inquiryReference: inquiryReference || null,
        }),
      }, actorId);
      setPayment(result);
      setLookupReference(result.reference);
      setPaymentKey("");
      notify(`Payment ${result.status.toLowerCase()}.`);
    } catch (requestError) {
      const message = requestError instanceof Error ? requestError.message : "Payment request failed.";
      setError(message);
      notify(`${message} The payment idempotency key is retained for retry.`, "error");
    } finally {
      setBusy(false);
    }
  }

  async function lookup(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setBusy(true);
    setError("");
    try {
      setPayment(await apiRequest<PaymentDto>(`/payments/${encodeURIComponent(lookupReference.trim())}`));
    } catch (requestError) {
      const message = requestError instanceof Error ? requestError.message : "Payment was not found.";
      setError(message);
      notify(message, "error");
    } finally {
      setBusy(false);
    }
  }

  return (
    <>
      <PageHeading eyebrow="PAYMENTS" title="Pay a bill" description="Select a service, inquire where supported, and submit a payment using the Payment Processing contract." />
      {error && <Message tone="error">{error}</Message>}
      <div className="two-column-layout payment-layout">
        <Panel title="Payment details" description="The biller service determines the required account reference and amount limits.">
          <form className="form-stack" onSubmit={pay}>
            <Field label="Biller service">
              <SelectInput required value={serviceId} onChange={(event) => { setServiceId(event.target.value); setInquiry(null); setInquiryReference(""); }} disabled={loadingServices || busy || Boolean(paymentKey)}>
                <option value="">{loadingServices ? "Loading services…" : "Select an active service"}</option>
                {services.map((service) => <option value={service.serviceId} key={service.serviceId}>{service.billerCode} · {service.serviceName}</option>)}
              </SelectInput>
            </Field>
            {selectedService && <div className="service-limits"><span>{selectedService.category} · {selectedService.billerCode}</span><small>Allowed: {formatMoney(selectedService.minAmount)} – {formatMoney(selectedService.maxAmount)}</small></div>}
            <Field label="Customer ID"><TextInput required value={customerId} onChange={(event) => setCustomerId(event.target.value)} placeholder="Customer GUID" disabled={busy || Boolean(paymentKey)} /></Field>
            <Field label={selectedService?.requiredFields[0]?.label || "Bill account reference"}>
              <TextInput required value={billAccountRef} onChange={(event) => { setBillAccountRef(event.target.value); setInquiry(null); setInquiryReference(""); }} placeholder={selectedService?.requiredFields[0]?.name || "Account number"} disabled={busy || Boolean(paymentKey)} />
            </Field>
            {selectedService?.supportsInquiry && (
              <div className="inquiry-callout">
                <div><strong>Bill inquiry</strong><small>Check the amount with the biller before payment.</small></div>
                <button type="button" className="button button-secondary" disabled={busy || Boolean(paymentKey) || !billAccountRef || !serviceId} onClick={() => void inquire()}>{busy ? <span className="spinner" /> : "Inquire"}</button>
                {inquiry && <div className={`inquiry-result ${inquiry.isSuccess ? "positive" : "negative"}`}>{inquiry.isSuccess ? `Inquiry confirmed · ${formatMoney(inquiry.amount)}` : inquiry.failureReason || "Inquiry was unsuccessful."}</div>}
              </div>
            )}
            <Field label="Amount (EGP)"><TextInput required type="number" step="0.01" min={selectedService?.minAmount || "0.01"} max={selectedService?.maxAmount} value={amount} onChange={(event) => setAmount(event.target.value)} disabled={busy || Boolean(paymentKey)} /></Field>
            <Field label="Inquiry reference (optional)"><TextInput value={inquiryReference} onChange={(event) => setInquiryReference(event.target.value)} placeholder="Returned by bill inquiry" disabled={busy || Boolean(paymentKey)} /></Field>
            <div className="payment-total">
              <span>Bill amount</span><strong>{formatMoney(Number(amount) || 0)}</strong>
              <span>Service fee</span><strong className="fee-note">Calculated by backend</strong>
              <span className="total-label">Total</span><strong className="total-label">{formatMoney(Number(amount) || 0)} + fee</strong>
            </div>
            {paymentKey && <p className="key-note">Retry uses the same key: <code>{paymentKey}</code></p>}
            <button className="button button-primary button-wide" disabled={busy || !serviceId || services.length === 0}>
              {busy ? <><span className="spinner" /> Processing…</> : paymentKey ? "Retry payment" : "Submit payment"}
            </button>
          </form>
          <Message tone="info">Fee calculation and payment status/history depend on Payment Processing endpoints. Those routes are declared in source but are not registered by the API host.</Message>
        </Panel>

        <div className="payment-side">
          <Panel title="Payment lookup" description="Retrieve status by payment reference.">
            <form className="inline-form" onSubmit={lookup}>
              <Field label="Payment reference"><TextInput required value={lookupReference} onChange={(event) => setLookupReference(event.target.value)} placeholder="PL-YYYYMMDD-…" /></Field>
              <button className="button button-secondary" disabled={busy}>{busy ? <span className="spinner" /> : "Look up"}</button>
            </form>
          </Panel>
          {payment ? (
            <Panel title="Payment status" description={`Reference ${payment.reference}`}>
              <div className="payment-status-summary"><StatusBadge value={payment.status} /><strong>{formatMoney(payment.total)}</strong></div>
              <div className="detail-list">
                <div><span>Payment amount</span><strong className="amount">{formatMoney(payment.amount)}</strong></div>
                <div><span>Fee</span><strong className="amount">{formatMoney(payment.fee)}</strong></div>
                <div><span>Reference</span><code>{payment.reference}</code></div>
                {payment.failureReason && <div><span>Reason</span><strong>{payment.failureReason}</strong></div>}
              </div>
              <h3 className="subsection-title">Status history</h3>
              {payment.statusChanges?.length ? (
                <DataTable headers={["Status", "Event", "Reason"]}>
                  {payment.statusChanges.map((change, index) => <tr key={`${change.eventName}-${index}`}><td>{change.toStatus}</td><td>{change.eventName}</td><td>{change.reason || "—"}</td></tr>)}
                </DataTable>
              ) : <EmptyState>The payment response does not include status history.</EmptyState>}
            </Panel>
          ) : (
            <Panel title="Payment summary" description="The backend returns the authoritative fee and total on submit.">
              <div className="summary-placeholder"><span>EGP</span><p>Choose a biller service to begin. Your server-calculated fee and payment status will appear here when the Payment Processing API is available.</p></div>
            </Panel>
          )}
          {inquiry && <p className="muted small-text">Inquiry reference: {inquiry.inquiryReference || "not supplied"} · {inquiry.isSuccess ? "Success" : "Not successful"}</p>}
        </div>
      </div>
      <p className="api-hint">Service list: <code>GET /api/catalog/services</code> · Payment calls: <code>POST /api/payments/inquiries</code>, <code>POST /api/payments</code>, <code>GET /api/payments/&#123;reference&#125;</code></p>
    </>
  );
}
