import { useState } from 'react';
import { Eye, EyeOff, LockKeyhole, Mail, Phone, UserRound } from 'lucide-react';
import { Link, useNavigate } from 'react-router-dom';
import { useAuth } from '../context/AuthContext';

export default function AuthPage({ mode }) {
  const isSignup = mode === 'signup';
  const { login, register } = useAuth();
  const navigate = useNavigate();
  const [visible, setVisible] = useState(false);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState('');
  const [form, setForm] = useState({ fullName: '', email: '', phone: '', password: '' });

  const update = (event) => setForm((current) => ({ ...current, [event.target.name]: event.target.value }));

  const submit = async (event) => {
    event.preventDefault();
    setError('');
    setLoading(true);
    try {
      if (isSignup) await register(form);
      else await login({ email: form.email, password: form.password });
      navigate('/app/dashboard');
    } catch (err) {
      setError(err.message);
    } finally {
      setLoading(false);
    }
  };

  return (
    <div className="auth-page">
      <aside className="auth-brand-panel">
        <Link className="brand brand-light" to="/"><span className="brand-mark">P</span><span>PayLink</span></Link>
        <div className="auth-quote"><span className="quote-mark">“</span><h2>Move money.<br />Pay with confidence.</h2><p>A single, protected place for your wallet and everyday payments.</p></div>
      </aside>
      <main className="auth-form-panel">
        <div className="auth-form-wrap">
          <span className="eyebrow">{isSignup ? 'Create your account' : 'Welcome back'}</span>
          <h1>{isSignup ? 'Join PayLink' : 'Sign in to PayLink'}</h1>
          <p className="auth-subtitle">{isSignup ? 'Set up your customer wallet in a few seconds.' : 'Access your wallet and payment activity.'}</p>
          {error && <div className="alert error">{error}</div>}
          <form onSubmit={submit}>
            {isSignup && <label><span>Full name</span><div className="input-wrap"><UserRound size={18} /><input name="fullName" value={form.fullName} onChange={update} placeholder="Your full name" required /></div></label>}
            <label><span>Email address</span><div className="input-wrap"><Mail size={18} /><input type="email" name="email" value={form.email} onChange={update} placeholder="you@example.com" required /></div></label>
            {isSignup && <label><span>Phone number</span><div className="input-wrap"><Phone size={18} /><input name="phone" value={form.phone} onChange={update} placeholder="01XXXXXXXXX" required /></div></label>}
            <label><span>Password</span><div className="input-wrap"><LockKeyhole size={18} /><input type={visible ? 'text' : 'password'} name="password" value={form.password} onChange={update} placeholder={isSignup ? 'At least 8 characters' : 'Enter your password'} minLength={isSignup ? 8 : 1} required /><button type="button" className="icon-button" onClick={() => setVisible((value) => !value)}>{visible ? <EyeOff size={18} /> : <Eye size={18} />}</button></div></label>
            <button className="button primary full large" disabled={loading}>{loading ? <><span className="spinner small" /> Please wait</> : isSignup ? 'Create account' : 'Sign in'}</button>
          </form>
          <p className="auth-switch">{isSignup ? 'Already have an account?' : 'New to PayLink?'} <Link to={isSignup ? '/login' : '/signup'}>{isSignup ? 'Sign in' : 'Create account'}</Link></p>
        </div>
      </main>
    </div>
  );
}
