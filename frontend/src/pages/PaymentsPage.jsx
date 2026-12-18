import { useEffect, useState } from 'react';
import { ArrowLeft, ArrowRight, CheckCircle2, Search, Zap } from 'lucide-react';
import { api } from '../lib/api';

const money = (value) => new Intl.NumberFormat('en-EG', { style: 'currency', currency: 'EGP' }).format(Number(value || 0));

export default function PaymentsPage() {
  const [services, setServices] = useState([]);
  const [dashboard, setDashboard] = useState(null);
  const [selected, setSelected] = useState(null);
  const [reference, setReference] = useState('');
  const [step, setStep] = useState('services');
  const [inquiry, setInquiry] = useState(null);
  const [topUpAmount, setTopUpAmount] = useState('');
  const [topUpReference, setTopUpReference] = useState('');
  const [result, setResult] = useState(null);
  const [error, setError] = useState('');
  const [loading, setLoading] = useState(false);

  useEffect(() => {
    Promise.all([api.services(), api.dashboard()])
      .then(([rows, summary]) => { setServices(rows); setDashboard(summary); })
      .catch((err) => setError(err.message));
  }, []);

  const inquire = async (event) => {
    event.preventDefault();
    setLoading(true); setError('');
    try {
      const accountRef = selected.billerCode === 'TOPUPNET' ? topUpReference : reference;
      const data = await api.inquiry({ serviceId: selected.serviceId, billAccountRef: accountRef });
      setInquiry(data);
      setStep(selected.billerCode === 'TOPUPNET' ? 'topup-review' : 'review');
    } catch (err) { setError(err.message); } finally { setLoading(false); }
  };

  const pay = async () => {
    setLoading(true); setError('');
    try {
      const isTopUp = selected.billerCode === 'TOPUPNET';
      const payAmount = isTopUp ? Number(topUpAmount) : inquiry.amount;
      const accountRef = isTopUp ? topUpReference : reference;
      const payment = await api.pay({
        serviceId: selected.serviceId,
        billAccountRef: accountRef,
        amount: payAmount,
        idempotencyKey: crypto.randomUUID(),
        inquiryId: null,
        inquiryReference: inquiry.inquiryReference,
      });
      setResult(payment);
      setStep('result');
    } catch (err) { setError(err.message); } finally { setLoading(false); }
  };

  if (step === 'result') return (
    <div className="page"><header className="page-header"><div><span className="eyebrow">Payment receipt</span><h1>{result.status === 'COMPLETED' ? 'Payment successful' : 'Payment processed'}</h1></div></header>
      <article className="receipt-card"><div className={`receipt-icon ${result.status === 'COMPLETED' ? 'success' : 'pending'}`}><CheckCircle2 size={30} /></div><h2>{money(result.total)}</h2><p>{selected.serviceName} · {selected.billerCode === 'TOPUPNET' ? topUpReference : reference}</p><dl><div><dt>Status</dt><dd>{result.status}</dd></div><div><dt>Reference</dt><dd>{result.reference}</dd></div><div><dt>Bill amount</dt><dd>{money(result.amount)}</dd></div><div><dt>Fee</dt><dd>{money(result.fee)}</dd></div></dl><button className="button primary full" onClick={() => { setStep('services'); setSelected(null); setReference(''); setTopUpReference(''); setTopUpAmount(''); setInquiry(null); setResult(null); }}>Make another payment</button></article>
    </div>
  );

  if (step === 'review') return (
    <div className="page"><button className="back-button" onClick={() => setStep('inquiry')}><ArrowLeft size={17} /> Back</button><header className="page-header"><div><span className="eyebrow">Confirm payment</span><h1>Review bill details</h1></div></header>
      {error && <div className="alert error">{error}</div>}
      <section className="review-layout"><article className="panel review-card"><div className="review-service"><span className="service-logo"><Zap /></span><div><strong>{selected.serviceName}</strong><small>{selected.billerCode}</small></div></div><dl><div><dt>Account reference</dt><dd>{reference}</dd></div><div><dt>Inquiry reference</dt><dd>{inquiry.inquiryReference || 'Not provided'}</dd></div><div><dt>Bill amount</dt><dd>{money(inquiry.amount)}</dd></div><div><dt>Available balance</dt><dd>{money(dashboard?.wallet.available)}</dd></div></dl></article>
      <aside className="panel confirmation-panel"><h2>Payment summary</h2><div className="summary-row"><span>Bill amount</span><strong>{money(inquiry.amount)}</strong></div><div className="summary-row"><span>Service fee</span><strong>Calculated at checkout</strong></div><div className="summary-total"><span>Total to pay</span><strong>{money(inquiry.amount)}</strong></div>{Number(dashboard?.wallet.available || 0) < Number(inquiry.amount) && <div className="alert error">Insufficient available balance. Add money to continue.</div>}<button className="button primary full" onClick={pay} disabled={loading || Number(dashboard?.wallet.available || 0) < Number(inquiry.amount)}>{loading ? <><span className="spinner small" /> Processing</> : <>Confirm and pay <ArrowRight size={18} /></>}</button></aside></section>
    </div>
  );

  if (step === 'topup-review') return (
    <div className="page">
      <button className="back-button" onClick={() => setStep('topup')}><ArrowLeft size={17} /> Back</button>
      <header className="page-header"><div><span className="eyebrow">TopUpNet</span><h1>Confirm mobile top-up</h1></div></header>
      {error && <div className="alert error">{error}</div>}
      <section className="review-layout">
        <article className="panel review-card">
          <div className="review-service"><span className="service-logo"><Zap /></span><div><strong>{inquiry.operator || 'Mobile top-up'}</strong><small>{topUpReference}</small></div></div>
          <div className="amount-options">
            {(inquiry.allowedAmounts?.length ? inquiry.allowedAmounts : [5, 10, 20, 50, 100]).map((amount) => (
              <button type="button" key={amount} className={`amount-option ${Number(topUpAmount) === amount ? 'active' : ''}`} onClick={() => setTopUpAmount(String(amount))}>
                {money(amount)}
              </button>
            ))}
          </div>
        </article>
        <aside className="panel confirmation-panel">
          <h2>Top-up summary</h2>
          <div className="summary-row"><span>Mobile number</span><strong>{topUpReference}</strong></div>
          <div className="summary-row"><span>Operator</span><strong>{inquiry.operator || 'TopUpNet'}</strong></div>
          <div className="summary-total"><span>Amount</span><strong>{topUpAmount ? money(topUpAmount) : 'Select amount'}</strong></div>
          {Number(dashboard?.wallet.available || 0) < Number(topUpAmount || 0) && <div className="alert error">Insufficient available balance. Add money to continue.</div>}
          <button className="button primary full" onClick={pay} disabled={loading || !topUpAmount || Number(dashboard?.wallet.available || 0) < Number(topUpAmount)}>
            {loading ? <><span className="spinner small" /> Processing</> : <>Confirm top-up <ArrowRight size={18} /></>}
          </button>
        </aside>
      </section>
    </div>
  );

  if (step === 'topup') return (
    <div className="page">
      <button className="back-button" onClick={() => setStep('services')}><ArrowLeft size={17} /> Back</button>
      <header className="page-header"><div><span className="eyebrow">TopUpNet</span><h1>Mobile top-up</h1></div></header>
      {error && <div className="alert error">{error}</div>}
      <article className="panel inquiry-card">
        <form onSubmit={inquire}>
          <label><span>Mobile number</span><div className="input-wrap"><Search size={18} /><input value={topUpReference} onChange={(event) => setTopUpReference(event.target.value)} placeholder="01012345678" pattern="01[0125][0-9]{8}" required /></div></label>
          <p className="demo-note">Supported test numbers: 01012345678, 01112345678, 01212345678, or 01512345678.</p>
          <button className="button primary full" disabled={loading}>{loading ? <><span className="spinner small" /> Checking number</> : <>Check mobile number <ArrowRight size={18} /></>}</button>
        </form>
      </article>
    </div>
  );

  if (step === 'inquiry' && selected) return (
    <div className="page"><button className="back-button" onClick={() => setStep('services')}><ArrowLeft size={17} /> Back</button><header className="page-header"><div><span className="eyebrow">{selected.billerCode}</span><h1>{selected.serviceName}</h1></div></header>
      {error && <div className="alert error">{error}</div>}
      <article className="panel inquiry-card"><div className="review-service"><span className="service-logo"><Zap /></span><div><strong>{selected.serviceName}</strong><small>{selected.requiredFields?.[0]?.label || 'Account reference'}</small></div></div><form onSubmit={inquire}><label><span>{selected.requiredFields?.[0]?.label || 'Account reference'}</span><div className="input-wrap"><Search size={18} /><input value={reference} onChange={(event) => setReference(event.target.value)} placeholder={selected.billerCode === 'ELECTROCO' ? 'Try 123456 or 678901' : (selected.requiredFields?.[0]?.name || 'Enter account reference')} required /></div></label>{selected.billerCode === 'ELECTROCO' && <p className="demo-note">Valid test meters: <strong>123456</strong> or <strong>678901</strong>. Other meter numbers return "Meter was not found."</p>}<button className="button primary full" disabled={loading}>{loading ? <><span className="spinner small" /> Checking bill</> : <>Inquire about bill <ArrowRight size={18} /></>}</button></form></article>
    </div>
  );

  return (
    <div className="page">
      <header className="page-header"><div><span className="eyebrow">Bill payments</span><h1>Choose a service</h1></div></header>
      {error && <div className="alert error">{error}</div>}
      <section className="service-grid">
        {services.map((service) => (
          <button className="service-card" key={service.serviceId} onClick={() => {
            setSelected(service);
            setError(service.supportsInquiry ? '' : 'This service does not support live inquiry yet.');
            if (service.billerCode === 'TOPUPNET') setStep('topup');
            else if (service.supportsInquiry) setStep('inquiry');
          }}>
            <span className="service-logo"><Zap /></span>
            <div><strong>{service.serviceName}</strong><small>{service.billerCode}</small></div>
            <ArrowRight size={18} />
          </button>
        ))}
      </section>
    </div>
  );
}
