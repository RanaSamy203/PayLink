import { ArrowRight, BadgeCheck, BellRing, ShieldCheck, WalletCards, Zap } from 'lucide-react';
import { Link } from 'react-router-dom';

export default function LandingPage() {
  return (
    <div className="landing">
      <header className="landing-nav">
        <Link className="brand" to="/"><span className="brand-mark">P</span><span>PayLink</span></Link>
        <nav><a href="#features">Features</a><a href="#how">How it works</a><a href="#services">Services</a></nav>
        <div className="nav-actions"><Link className="button ghost" to="/login">Sign in</Link><Link className="button primary" to="/signup">Create account</Link></div>
      </header>

      <main>
        <section className="hero-section">
          <div className="hero-copy">
            <div className="eyebrow"><ShieldCheck size={16} /> Secure digital payments</div>
            <h1>One wallet for every bill.</h1>
            <p>Manage your balance, pay essential services, and track every payment from one beautifully simple dashboard.</p>
            <div className="hero-actions"><Link className="button primary large" to="/signup">Get started <ArrowRight size={18} /></Link><Link className="button ghost large" to="/login">Sign in</Link></div>
            <div className="trust-row"><span><BadgeCheck size={17} /> Secure account</span><span><BellRing size={17} /> Real-time updates</span></div>
          </div>
          <div className="hero-visual">
            <div className="phone-card">
              <div className="phone-top"><span>Good morning</span><span className="mini-avatar">P</span></div>
              <div className="balance-panel"><small>Available balance</small><strong>EGP 3,850.00</strong><div><span>Demo dashboard preview</span></div></div>
              <div className="mini-actions"><span><Zap />Pay bills</span><span><WalletCards />Add money</span></div>
              <div className="preview-list"><div><span className="service-icon">EC</span><p><strong>ElectroCo</strong><small>Electricity · 2,350 EGP</small></p><b>Paid</b></div></div>
            </div>
          </div>
        </section>

        <section className="feature-section" id="features">
          <div className="section-heading"><span>Built for daily life</span><h2>Everything you need, in one place</h2></div>
          <div className="feature-grid">
            <article><span className="feature-icon"><WalletCards /></span><h3>Digital wallet</h3><p>Add demo funds and keep a clear view of your available balance.</p></article>
            <article><span className="feature-icon"><Zap /></span><h3>Instant bill payments</h3><p>Inquire, review, confirm, and pay supported utility services.</p></article>
            <article><span className="feature-icon"><ShieldCheck /></span><h3>Protected activity</h3><p>Your account session keeps wallet and payment activity customer-specific.</p></article>
          </div>
        </section>

        <section className="how-section" id="how">
          <div className="section-heading"><span>Simple by design</span><h2>Pay in three steps</h2></div>
          <div className="steps"><article><b>01</b><h3>Fund your wallet</h3><p>Use the clearly labeled demo top-up flow.</p></article><article><b>02</b><h3>Select a service</h3><p>Choose a biller and enter the requested account reference.</p></article><article><b>03</b><h3>Review and pay</h3><p>Confirm the amount and receive a digital receipt.</p></article></div>
        </section>

        <section className="services-section" id="services"><div className="section-heading"><span>Available services</span><h2>Utilities and top-ups</h2></div><div className="service-pills"><span>ElectroCo Electricity</span><span>AquaCo Water</span><span>TopUpNet Mobile</span></div></section>
      </main>
    </div>
  );
}
