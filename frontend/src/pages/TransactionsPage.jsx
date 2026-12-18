import { useEffect, useMemo, useState } from 'react';
import { ArrowDownToLine, ArrowUpRight, Search } from 'lucide-react';
import { api } from '../lib/api';

const money = (value) => new Intl.NumberFormat('en-EG', { style: 'currency', currency: 'EGP' }).format(Number(value || 0));

export default function TransactionsPage() {
  const [ledger, setLedger] = useState([]);
  const [payments, setPayments] = useState([]);
  const [search, setSearch] = useState('');
  const [type, setType] = useState('All');
  const [status, setStatus] = useState('All');
  const [error, setError] = useState('');

  useEffect(() => {
    Promise.all([api.ledger(), api.payments()])
      .then(([entries, rows]) => { setLedger(entries); setPayments(rows); })
      .catch((err) => setError(err.message));
  }, []);

  const rows = useMemo(() => {
    const ledgerRows = ledger
      .filter((entry) => entry.entryType === 'TopUp')
      .map((entry) => ({
        id: entry.id,
        reference: entry.operationKey,
        description: 'Demo wallet top-up',
        type: 'Deposit',
        amount: entry.amount,
        date: entry.createdAt,
        status: 'Completed',
      }));
    const paymentRows = payments.map((payment) => ({
      id: payment.id,
      reference: payment.reference,
      description: 'Biller payment',
      type: 'Payment',
      amount: payment.status === 'Rejected' || payment.status === 'Failed'
        ? 0
        : payment.status === 'Cancelled'
          ? payment.total
          : -payment.total,
      date: payment.updatedAt,
      status: payment.status,
      rawStatus: payment.rawStatus,
    }));
    return [...ledgerRows, ...paymentRows]
      .filter((row) => type === 'All' || row.type === type)
      .filter((row) => status === 'All' || String(row.status).toLowerCase() === status.toLowerCase())
      .filter((row) => `${row.reference} ${row.description}`.toLowerCase().includes(search.toLowerCase()))
      .sort((a, b) => new Date(b.date) - new Date(a.date));
  }, [ledger, payments, search, type, status]);

  return (
    <div className="page">
      <header className="page-header"><div><span className="eyebrow">Activity</span><h1>Transactions</h1></div></header>
      {error && <div className="alert error">{error}</div>}
      <section className="panel transactions-panel">
        <div className="transaction-tools">
          <div className="input-wrap search-input"><Search size={18} /><input value={search} onChange={(event) => setSearch(event.target.value)} placeholder="Search reference or description" /></div>
          <select value={type} onChange={(event) => setType(event.target.value)}><option>All</option><option>Deposit</option><option>Payment</option></select>
          <select value={status} onChange={(event) => setStatus(event.target.value)}>
            <option>All</option>
            <option>Pending</option>
            <option>Processing</option>
            <option>Completed</option>
            <option>Failed</option>
            <option>Rejected</option>
            <option>Cancelled</option>
          </select>
        </div>
        <div className="table-wrap"><table><thead><tr><th>Transaction</th><th>Type</th><th>Status</th><th>Date</th><th>Amount</th></tr></thead><tbody>
          {rows.map((row) => <tr key={`${row.id}-${row.reference}`}><td><div className="transaction-name"><span className={`activity-icon ${row.amount >= 0 ? 'green' : 'coral'}`}>{row.amount >= 0 ? <ArrowDownToLine /> : <ArrowUpRight />}</span><div><strong>{row.description}</strong><small>{row.reference}</small></div></div></td><td>{row.type}</td><td><span className={`status-pill ${row.status === 'Completed' ? 'success' : ''}`}>{row.status}</span></td><td>{new Date(row.date).toLocaleString()}</td><td className={row.amount >= 0 ? 'positive' : 'negative'}>{row.amount >= 0 ? '+' : ''}{money(row.amount)}</td></tr>)}
          {!rows.length && <tr><td colSpan="5"><div className="empty-state">No transactions match your filters.</div></td></tr>}
        </tbody></table></div>
      </section>
    </div>
  );
}
