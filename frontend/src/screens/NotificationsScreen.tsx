import { useEffect, useState } from "react";
import { formatDate, notificationsRequest, type NotificationItem, jsonBody } from "../api";
import type { ToastMessage } from "../App";
import { DataTable, EmptyState, Field, Message, PageHeading, Panel, SelectInput, StatusBadge, TextInput } from "../components";

export function NotificationsScreen({ actorId, notify }: { actorId: string; notify: (text: string, tone?: ToastMessage["tone"]) => void }) {
  const [items, setItems] = useState<NotificationItem[]>([]);
  const [paymentId, setPaymentId] = useState("");
  const [undeliveredOnly, setUndeliveredOnly] = useState(false);
  const [channel, setChannel] = useState("Sms");
  const [providerDown, setProviderDown] = useState(false);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");

  async function load() {
    setLoading(true);
    setError("");
    const query = paymentId.trim() ? `?paymentId=${encodeURIComponent(paymentId.trim())}` : "";
    try {
      setItems(await notificationsRequest<NotificationItem[]>(undeliveredOnly ? "/undelivered" : `/${query}`));
    } catch (requestError) {
      const message = requestError instanceof Error ? requestError.message : "Notifications could not be loaded.";
      setError(message);
      notify(message, "error");
    } finally {
      setLoading(false);
    }
  }

  useEffect(() => { void load(); }, [undeliveredOnly]);

  async function switchProvider(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setBusy(true);
    setError("");
    try {
      await notificationsRequest(`/mock-providers/${channel}`, {
        method: "PUT",
        body: jsonBody({ down: providerDown }),
      }, actorId);
      notify(`${channel} provider marked ${providerDown ? "down" : "available"}.`);
    } catch (requestError) {
      const message = requestError instanceof Error ? requestError.message : "Provider status could not be changed.";
      setError(message);
      notify(message, "error");
    } finally {
      setBusy(false);
    }
  }

  return (
    <>
      <PageHeading eyebrow="CUSTOMER MESSAGING" title="Notifications" description="Review delivery history and undelivered messages from the Notifications service." action={<button className="button button-secondary" onClick={() => void load()} disabled={loading}>↻ Refresh</button>} />
      {error && <Message tone="error">{error}</Message>}
      <div className="two-column-layout">
        <Panel title="Delivery records" description="Latest 200 messages, or filter by payment ID.">
          <form className="filter-row notification-filter" onSubmit={(event) => { event.preventDefault(); void load(); }}>
            <Field label="Payment ID"><TextInput value={paymentId} onChange={(event) => setPaymentId(event.target.value)} placeholder="Optional payment GUID" /></Field>
            <Field label="View">
              <SelectInput value={undeliveredOnly ? "undelivered" : "all"} onChange={(event) => setUndeliveredOnly(event.target.value === "undelivered")}>
                <option value="all">All notifications</option><option value="undelivered">Undelivered only</option>
              </SelectInput>
            </Field>
            <button className="button button-primary" disabled={loading}>Filter</button>
          </form>
          {loading ? <div className="table-loading">Loading notifications…</div> : (
            <DataTable headers={["Created", "Event", "Channel", "Recipient", "Status", "Attempts"]} empty={items.length === 0}>
              {items.map((item) => <tr key={item.id}><td>{formatDate(item.createdAt)}</td><td>{item.event}</td><td>{item.channel}</td><td>{item.recipient}</td><td><StatusBadge value={item.status} /></td><td>{item.attempts}</td></tr>)}
            </DataTable>
          )}
        </Panel>
        <Panel title="Message details" description="Message content returned by GET /api/notifications.">
          {items.length ? (
            <div className="notification-list">
              {items.slice(0, 5).map((item) => <article key={item.id} className="notification-item"><div className="notification-icon">◌</div><div><div className="notification-item-title"><strong>{item.channel} · {item.event}</strong><StatusBadge value={item.status} /></div><p>{item.body}</p><small>{item.paymentId || "No payment ID"} · {formatDate(item.createdAt)}</small></div></article>)}
            </div>
          ) : <EmptyState>No notifications match this view.</EmptyState>}
        </Panel>
      </div>
      <Panel title="Mock provider controls" description="The backend exposes this control for demo and test scenarios.">
        <form className="provider-form" onSubmit={switchProvider}>
          <Field label="Channel"><SelectInput value={channel} onChange={(event) => setChannel(event.target.value)}><option>Sms</option><option>Email</option><option>Push</option></SelectInput></Field>
          <Field label="Provider state"><SelectInput value={providerDown ? "down" : "available"} onChange={(event) => setProviderDown(event.target.value === "down")}><option value="available">Available</option><option value="down">Down</option></SelectInput></Field>
          <button className="button button-secondary" disabled={busy}>{busy ? <span className="spinner" /> : "Update mock provider"}</button>
        </form>
      </Panel>
      <p className="api-hint">API: <code>GET /api/notifications</code>, <code>GET /api/notifications/undelivered</code>, <code>PUT /api/notifications/mock-providers/&#123;channel&#125;</code></p>
    </>
  );
}
