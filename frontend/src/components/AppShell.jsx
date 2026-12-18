import { NavLink, Outlet, useNavigate } from 'react-router-dom';
import {
  ArrowLeftRight,
  LayoutDashboard,
  LogOut,
  ReceiptText,
  Settings,
  UserRound,
  WalletCards,
  Zap,
} from 'lucide-react';
import { useAuth } from '../context/AuthContext';

export default function AppShell() {
  const { user, logout } = useAuth();
  const navigate = useNavigate();

  const signOut = async () => {
    await logout();
    navigate('/login');
  };

  const links = [
    { to: '/app/dashboard', label: 'Overview', icon: LayoutDashboard },
    { to: '/app/wallet', label: 'Wallet', icon: WalletCards },
    { to: '/app/payments', label: 'Make payment', icon: Zap },
    { to: '/app/transactions', label: 'Transactions', icon: ArrowLeftRight },
    { to: '/app/profile', label: 'Profile', icon: Settings },
  ];

  return (
    <div className="app-shell">
      <aside className="sidebar">
        <button className="brand brand-button" onClick={() => navigate('/app/dashboard')}>
          <span className="brand-mark">P</span>
          <span>PayLink</span>
        </button>
        <nav className="sidebar-nav">
          {links.map(({ to, label, icon: Icon }) => (
            <NavLink key={to} to={to} className={({ isActive }) => `nav-item ${isActive ? 'active' : ''}`}>
              <Icon size={19} />
              <span>{label}</span>
            </NavLink>
          ))}
        </nav>
        <button className="sidebar-profile" onClick={() => navigate('/app/profile')}>
          <span className="avatar"><UserRound size={18} /></span>
          <span className="profile-copy">
            <strong>{user?.fullName || 'Customer'}</strong>
            <small>{user?.email || 'PayLink account'}</small>
          </span>
          <ReceiptText size={16} />
        </button>
        <button className="logout-button" onClick={signOut}>
          <LogOut size={18} /> Sign out
        </button>
      </aside>
      <main className="main-content">
        <Outlet />
      </main>
    </div>
  );
}
