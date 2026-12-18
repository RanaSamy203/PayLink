import { useState } from "react";
import { apiRequest, jsonBody } from "../api";
import type { ToastMessage } from "../App";
import { Field, Message, PageHeading, Panel, SelectInput, TextInput } from "../components";

interface CreatedAccount {
  id: string;
  walletId: string;
}

interface Customer {
  id: string;
  walletId: string;
  fullName: string;
  phone: string;
  verificationLevel: string;
  status: string;
}

export function AccountsScreen({ actorId, notify }: { actorId: string; notify: (text: string, tone?: ToastMessage["tone"]) => void }) {
  const [kind, setKind] = useState<"customers" | "agents">("customers");
  const [fullName, setFullName] = useState("");
  const [phone, setPhone] = useState("");
  const [busy, setBusy] = useState(false);
  const [created, setCreated] = useState<CreatedAccount | null>(null);
  const [customerId, setCustomerId] = useState("");
  const [customer, setCustomer] = useState<Customer | null>(null);
  const [level, setLevel] = useState("Basic");
  const [reason, setReason] = useState("");
  const [error, setError] = useState("");

  async function createAccount(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setBusy(true);
    setError("");
    try {
      const result = await apiRequest<CreatedAccount>(`/accounts/${kind}`, {
        method: "POST",
        body: jsonBody({ fullName, phone }),
      }, actorId);
      setCreated(result);
      setFullName("");
      setPhone("");
      if (kind === "customers") setCustomerId(result.id);
      notify(`${kind === "customers" ? "Customer" : "Agent"} account created.`);
    } catch (requestError) {
      const message = requestError instanceof Error ? requestError.message : "Account creation failed.";
      setError(message);
      notify(message, "error");
    } finally {
      setBusy(false);
    }
  }

  async function loadCustomer(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setBusy(true);
    setError("");
    setCustomer(null);
    try {
      setCustomer(await apiRequest<Customer>(`/accounts/customers/${encodeURIComponent(customerId.trim())}`));
    } catch (requestError) {
      const message = requestError instanceof Error ? requestError.message : "Unable to load customer.";
      setError(message);
      notify(message, "error");
    } finally {
      setBusy(false);
    }
  }

  async function updateVerification(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setBusy(true);
    setError("");
    try {
      const updated = await apiRequest<Customer>(`/accounts/customers/${customer?.id ?? customerId.trim()}/verification`, {
        method: "PUT",
        body: jsonBody({ level, reason }),
      }, actorId);
      setCustomer(updated);
      setReason("");
      notify("Customer verification updated.");
    } catch (requestError) {
      const message = requestError instanceof Error ? requestError.message : "Verification update failed.";
      setError(message);
      notify(message, "error");
    } finally {
      setBusy(false);
    }
  }

  return (
    <>
      <PageHeading eyebrow="CUSTOMER OPERATIONS" title="Accounts" description="Create customer and agent accounts, look up customer details, and update verification." />
      {error && <Message tone="error">{error}</Message>}
      <div className="two-column-layout">
        <Panel title="Create an account" description="A wallet is created with each customer or agent.">
          <div className="segmented-control" role="tablist" aria-label="Account type">
            <button type="button" className={kind === "customers" ? "selected" : ""} onClick={() => setKind("customers")} role="tab" aria-selected={kind === "customers"}>Customer</button>
            <button type="button" className={kind === "agents" ? "selected" : ""} onClick={() => setKind("agents")} role="tab" aria-selected={kind === "agents"}>Agent</button>
          </div>
          <form className="form-stack" onSubmit={createAccount}>
            <Field label="Full name"><TextInput required maxLength={200} value={fullName} onChange={(event) => setFullName(event.target.value)} placeholder="e.g. Amira Hassan" /></Field>
            <Field label="Phone number"><TextInput required maxLength={20} value={phone} onChange={(event) => setPhone(event.target.value)} placeholder="+20 100 000 0000" /></Field>
            <button className="button button-primary" disabled={busy}>{busy ? <span className="spinner" /> : "＋"} Create {kind === "customers" ? "customer" : "agent"}</button>
          </form>
          {created && (
            <div className="result-card">
              <span className="result-check">✓</span>
              <div><strong>{kind === "customers" ? "Customer" : "Agent"} created</strong><small>Account ID: {created.id}</small><small>Wallet ID: {created.walletId}</small></div>
            </div>
          )}
        </Panel>

        <Panel title="Customer profile" description="Retrieve a customer by ID and update their verification level.">
          <form className="inline-form" onSubmit={loadCustomer}>
            <Field label="Customer ID"><TextInput required value={customerId} onChange={(event) => setCustomerId(event.target.value)} placeholder="Customer GUID" /></Field>
            <button className="button button-secondary" disabled={busy}>{busy ? <span className="spinner" /> : "Load profile"}</button>
          </form>
          {customer && (
            <div className="profile-card">
              <div className="profile-avatar">{customer.fullName.slice(0, 1).toUpperCase()}</div>
              <div className="profile-main"><strong>{customer.fullName}</strong><span>{customer.phone}</span><small>Customer ID · {customer.id}</small></div>
              <span className="badge badge-neutral">{customer.verificationLevel}</span>
            </div>
          )}
          <form className="form-stack verification-form" onSubmit={updateVerification}>
            <Field label="Verification level">
              <SelectInput value={level} onChange={(event) => setLevel(event.target.value)}>
                <option value="Basic">Basic</option><option value="Verified">Verified</option>
              </SelectInput>
            </Field>
            <Field label="Reason" hint="Required and recorded in the audit trail.">
              <TextInput required value={reason} onChange={(event) => setReason(event.target.value)} placeholder="Reason for the change" />
            </Field>
            <button className="button button-primary" disabled={busy || (!customer && !customerId.trim())}>
              {busy ? <span className="spinner" /> : "Update verification"}
            </button>
          </form>
          <p className="api-hint"><code>GET /api/accounts/customers/&#123;id&#125;</code> · <code>PUT /api/accounts/customers/&#123;id&#125;/verification</code></p>
        </Panel>
      </div>
    </>
  );
}
