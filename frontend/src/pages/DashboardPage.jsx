import { useEffect, useState } from 'react';
import { ArrowDownToLine, ArrowUpRight, Plus, Zap } from 'lucide-react';
import { Link } from 'react-router-dom';
import { api } from '../lib/api';

const money = (value) => new Intl.NumberFormat('en-EG', { style: 'currency', currency: 'EGP' }).format(Number(value || 0));

export default function DashboardPage() {
  const [data, setData] = useState(null);
  const [error, setError] = useState('');

  useEffect(() => {
    api.dashboard().then(setData).catch((err) => setError(err.message));
  }, []);

  if (error) return <div className="alert error">{error}</div>;
  if (!data) return <div className="page-loading"><span className="spinner" /><p>Loading dashboard...</p></div>;

  return (
    <div className="page">
      <header className="page-header"><div><span className="eyebrow">Customer dashboard</span><h1>Good to see you, {data.customer.fullName.split(' ')[0]}.</h1></div><Link className="button primary" to="/app/payments"><Zap size={18} /> New payment</Link></header>
      <section className="dashboard-grid">
        <article className="balance-card">
          <div className="card-label"><span>Available balance</span><span className="status-dot">Live</span></div>
          <strong>{money(data.wallet.available)}</strong>
          <p>{money(data.wallet.held)} currently on hold</p>
          <div className="balance-actions"><Link className="button white" to="/app/wallet"><Plus size={17} /> Add money</Link></div>
        </article>
        <article className="metric-card"><span className="metric-icon green"><ArrowDownToLine /></span><div><small>Total added</small><strong>{money(data.wallet.totalAdded)}</strong></div></article>
        <article className="metric-card"><span className="metric-icon coral"><ArrowUpRight /></span><div><small>Total spent</small><strong>{money(data.wallet.totalSpent)}</strong></div></article>
      </section>
      <section className="dashboard-columns">
        <article className="panel"><div className="panel-header"><div><span className="eyebrow">Recent activity</span><h2>Wallet transactions</h2></div><Link to="/app/transactions">View all</Link></div>
          <div className="activity-list">
            {data.recentTransactions.length ? data.recentTransactions.map((entry) => (
              <div className="activity-row" key={entry.id}><span className={`activity-icon ${entry.entryType === 'TopUp' ? 'green' : 'coral'}`}>{entry.entryType === 'TopUp' ? <ArrowDownToLine /> : <ArrowUpRight />}</span><div><strong>{entry.description}</strong><small>{new Date(entry.createdAt).toLocaleString()}</small></div><b className={Number(entry.amount) >= 0 ? 'positive' : 'negative'}>{Number(entry.amount) >= 0 ? '+' : ''}{money(entry.amount)}</b></div>
            )) : <div className="empty-state">No wallet transactions yet.</div>}
          </div>
        </article>
        <aside className="quick-panel"><div className="panel-header"><h2>Quick actions</h2></div><Link to="/app/payments" className="quick-action"><span className="quick-icon purple"><Zap /></span><div><strong>Pay a bill</strong><small>Choose a biller and service</small></div><ArrowUpRight /></Link><Link to="/app/wallet" className="quick-action"><span className="quick-icon green"><Plus /></span><div><strong>Add money</strong><small>Top up with demo funds</small></div><ArrowUpRight /></Link></aside>
      </section>
    </div>
  );
}
