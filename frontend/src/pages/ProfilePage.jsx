import { useEffect, useState } from 'react';
import { Mail, Phone, ShieldCheck, UserRound } from 'lucide-react';
import { api } from '../lib/api';

export default function ProfilePage() {
  const [profile, setProfile] = useState(null);
  useEffect(() => { api.me().then(setProfile).catch(() => setProfile(null)); }, []);
  if (!profile) return <div className="page-loading"><span className="spinner" /></div>;
  return (
    <div className="page">
      <header className="page-header"><div><span className="eyebrow">Account settings</span><h1>Profile</h1></div></header>
      <section className="profile-layout">
        <article className="profile-card"><span className="profile-avatar"><UserRound /></span><h2>{profile.fullName}</h2><p>{profile.email}</p><span className="status-pill success">{profile.status}</span></article>
        <article className="panel profile-details"><div className="panel-header"><h2>Account information</h2></div><dl><div><dt><UserRound /> Full name</dt><dd>{profile.fullName}</dd></div><div><dt><Mail /> Email</dt><dd>{profile.email}</dd></div><div><dt><Phone /> Phone</dt><dd>{profile.phone}</dd></div><div><dt><ShieldCheck /> Verification level</dt><dd>{profile.verificationLevel}</dd></div></dl></article>
      </section>
    </div>
  );
}
