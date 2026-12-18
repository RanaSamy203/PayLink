import { useRef, useState } from "react";
import { apiRequest, formatDate, formatMoney, jsonBody } from "../api";
import type { ToastMessage } from "../App";
import { DataTable, EmptyState, Field, Loading, Message, PageHeading, Panel, TextInput } from "../components";
import type { LedgerEntry, WalletBalance } from "../api";

export function WalletScreen({ actorId, notify }: { actorId: string; notify: (text: string, tone?: ToastMessage["tone"]) => void }) {
  const [walletId, setWalletId] = useState("");
  const [balance, setBalance] = useState<WalletBalance | null>(null);
  const [entries, setEntries] = useState<LedgerEntry[]>([]);
  const [amount, setAmount] = useState("1000.00");
  const [idempotencyKey, setIdempotencyKey] = useState("");
  const [loadingWallet, setLoadingWallet] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const keyRef = useRef("");

  async function loadWallet(id = walletId.trim()) {
    if (!id) return;
    setLoadingWallet(true);
    setError("");
    try {
      const [nextBalance, ledger] = await Promise.all([
        apiRequest<WalletBalance>(`/wallets/${encodeURIComponent(id)}`),
        apiRequest<LedgerEntry[]>(`/wallets/${encodeURIComponent(id)}/ledger`),
      ]);
      setBalance(nextBalance);
      setEntries(ledger);
    } catch (requestError) {
      const message = requestError instanceof Error ? requestError.message : "Wallet could not be loaded.";
      setError(message);
      notify(message, "error");
    } finally {
      setLoadingWallet(false);
    }
  }

  async function topUp(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const id = walletId.trim();
    if (!keyRef.current) {
      keyRef.current = crypto.randomUUID();
      setIdempotencyKey(keyRef.current);
    }
    setBusy(true);
    setError("");
    try {
      const next = await apiRequest<WalletBalance>(`/wallets/${encodeURIComponent(id)}/top-ups`, {
        method: "POST",
        body: jsonBody({ amount: Number(amount), idempotencyKey: keyRef.current }),
      }, actorId);
      setBalance(next);
      keyRef.current = "";
      setIdempotencyKey("");
      notify("Wallet topped up successfully.");
      void loadWallet(id);
    } catch (requestError) {
      const message = requestError instanceof Error ? requestError.message : "Top-up failed.";
      setError(message);
      notify(`${message} Retry to reuse the same idempotency key.`, "error");
    } finally {
      setBusy(false);
    }
  }

  return (
    <>
      <PageHeading eyebrow="FINANCE" title="Wallet" description="View available and held funds, top up a wallet, and inspect its ledger." />
      {error && <Message tone="error">{error}</Message>}
      <Panel title="Find a wallet" description="Use a wallet ID returned when creating a customer or agent.">
        <form className="wallet-search" onSubmit={(event) => { event.preventDefault(); void loadWallet(); }}>
          <Field label="Wallet ID"><TextInput required value={walletId} onChange={(event) => setWalletId(event.target.value)} placeholder="Wallet GUID" disabled={Boolean(idempotencyKey) || busy} /></Field>
          <button className="button button-primary" disabled={loadingWallet || !walletId.trim()}>{loadingWallet ? <span className="spinner" /> : "View wallet"}</button>
        </form>
      </Panel>

      {balance && (
        <>
          <div className="balance-grid">
            <article className="balance-card balance-available"><div className="balance-card-label"><span className="balance-indicator" /> Available</div><strong>{formatMoney(balance.available)}</strong><small>Spendable balance</small><span className="balance-decoration">◈</span></article>
            <article className="balance-card balance-held"><div className="balance-card-label"><span className="balance-indicator held-indicator" /> Held</div><strong>{formatMoney(balance.held)}</strong><small>Reserved for transactions</small><span className="balance-decoration">◌</span></article>
          </div>
          <div className="two-column-layout">
            <Panel title="Add funds" description="Top-ups are idempotent. A retry reuses the same key.">
              <form className="form-stack" onSubmit={topUp}>
                <Field label="Amount (EGP)"><TextInput required type="number" min="0.01" step="0.01" value={amount} onChange={(event) => setAmount(event.target.value)} disabled={Boolean(idempotencyKey) || busy} /></Field>
                <div className="amount-preview"><span>Top-up amount</span><strong>{formatMoney(Number(amount) || 0)}</strong></div>
                {idempotencyKey && <p className="key-note">Retry key preserved: <code>{idempotencyKey}</code></p>}
                <button className="button button-primary" disabled={busy || !walletId.trim()}>{busy ? <><span className="spinner" /> Processing…</> : idempotencyKey ? "Retry top-up" : "＋ Top up wallet"}</button>
              </form>
            </Panel>
            <Panel title="Wallet details" description="Real-time balance and activity from the Finance API.">
              <div className="detail-list">
                <div><span>Wallet ID</span><code>{walletId}</code></div>
                <div><span>Available balance</span><strong className="amount">{formatMoney(balance.available)}</strong></div>
                <div><span>Held balance</span><strong className="amount">{formatMoney(balance.held)}</strong></div>
              </div>
              <button className="button button-quiet" onClick={() => void loadWallet()} disabled={loadingWallet}>{loadingWallet ? <Loading label="Refreshing" /> : "↻ Refresh wallet"}</button>
            </Panel>
          </div>
          <Panel title="Ledger activity" description={`${entries.length} ${entries.length === 1 ? "entry" : "entries"} · newest first`} action={<span className="muted small-text">Amounts in EGP</span>}>
            <DataTable headers={["Date", "Type", "Bucket", "Description", "Related payment", "Amount"]} empty={entries.length === 0}>
              {entries.map((entry) => (
                <tr key={entry.id}>
                  <td>{formatDate(entry.createdAt)}</td><td><span className="type-pill">{entry.entryType}</span></td><td>{entry.bucket}</td>
                  <td>{entry.description}</td><td>{entry.paymentId ? <code>{entry.paymentId}</code> : "—"}</td>
                  <td className="amount">{formatMoney(entry.amount)}</td>
                </tr>
              ))}
            </DataTable>
          </Panel>
        </>
      )}
      {!balance && !loadingWallet && <EmptyState>Enter a wallet ID to load its balance and ledger.</EmptyState>}
    </>
  );
}
