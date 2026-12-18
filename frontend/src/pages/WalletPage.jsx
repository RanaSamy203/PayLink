import { useEffect, useState } from 'react';
import { ArrowDownToLine, CheckCircle2, CircleDollarSign } from 'lucide-react';
import { api } from '../lib/api';

const money = (value) => new Intl.NumberFormat('en-EG', { style: 'currency', currency: 'EGP' }).format(Number(value || 0));

export default function WalletPage() {
  const [dashboard, setDashboard] = useState(null);
  const [ledger, setLedger] = useState([]);
  const [amount, setAmount] = useState('');
  const [loading, setLoading] = useState(false);
  const [message, setMessage] = useState(null);

  const refresh = async () => {
    const [summary, entries] = await Promise.all([api.dashboard(), api.ledger()]);
    setDashboard(summary);
    setLedger(entries);
  };

  useEffect(() => { refresh().catch((err) => setMessage({ type: 'error', text: err.message })); }, []);

  const topUp = async (event) => {
    event.preventDefault();
    setLoading(true);
    setMessage(null);
    try {
      const result = await api.topUp({ amount: Number(amount), idempotencyKey: crypto.randomUUID() });
      setAmount('');
      await refresh();
      setMessage({ type: 'success', text: `Demo top-up successful. New balance: ${money(result.balance.available)}` });
    } catch (err) {
      setMessage({ type: 'error', text: err.message });
    } finally {
      setLoading(false);
    }
  };

  return (
    <div className="page">
      <header className="page-header"><div><span className="eyebrow">Wallet</span><h1>Manage your money</h1></div></header>
      {message && <div className={`alert ${message.type}`}>{message.type === 'success' && <CheckCircle2 size={18} />} {message.text}</div>}
      <section className="wallet-layout">
        <article className="balance-card wallet-card">
          <span>Available balance</span><strong>{dashboard ? money(dashboard.wallet.available) : '—'}</strong>
          <p>{dashboard ? `${money(dashboard.wallet.held)} currently on hold` : 'Loading...'}</p>
        </article>
        <article className="panel topup-panel">
          <div className="panel-header"><div><span className="eyebrow">Demo top-up</span><h2>Add money</h2></div><CircleDollarSign /></div>
          <p className="demo-note">This is a simulated wallet top-up. No real money or payment gateway is used.</p>
          <form onSubmit={topUp}>
            <label><span>Amount</span><div className="amount-input"><b>EGP</b><input type="number" min="0.01" step="0.01" value={amount} onChange={(event) => setAmount(event.target.value)} placeholder="0.00" required /></div></label>
            <button className="button primary full" disabled={loading || !amount}>{loading ? <><span className="spinner small" /> Processing</> : <><ArrowDownToLine size={18} /> Add demo funds</>}</button>
          </form>
        </article>
      </section>
      <section className="panel wallet-history"><div className="panel-header"><div><span className="eyebrow">Wallet activity</span><h2>Transaction history</h2></div></div>
        <div className="table-wrap"><table><thead><tr><th>Description</th><th>Type</th><th>Date</th><th>Amount</th></tr></thead><tbody>
          {ledger.map((entry) => <tr key={entry.id}><td>{entry.description}</td><td><span className="table-pill">{entry.entryType}</span></td><td>{new Date(entry.createdAt).toLocaleString()}</td><td className={Number(entry.amount) >= 0 ? 'positive' : 'negative'}>{Number(entry.amount) >= 0 ? '+' : ''}{money(entry.amount)}</td></tr>)}
          {!ledger.length && <tr><td colSpan="4"><div className="empty-state">No wallet activity yet.</div></td></tr>}
        </tbody></table></div>
      </section>
    </div>
  );
}
