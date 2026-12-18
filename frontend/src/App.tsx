import { useEffect, useState } from "react";
import { AccountsScreen } from "./screens/AccountsScreen";
import { CatalogScreen } from "./screens/CatalogScreen";
import { DashboardScreen } from "./screens/DashboardScreen";
import { NotificationsScreen } from "./screens/NotificationsScreen";
import { PaymentsScreen } from "./screens/PaymentsScreen";
import { ReconciliationScreen } from "./screens/ReconciliationScreen";
import { WalletScreen } from "./screens/WalletScreen";

export type AppPage = "dashboard" | "catalog" | "accounts" | "wallet" | "payments" | "notifications" | "reconciliation";

const navigation: { id: AppPage; label: string; icon: string }[] = [
  { id: "dashboard", label: "Overview", icon: "◫" },
  { id: "catalog", label: "Catalog", icon: "▦" },
  { id: "accounts", label: "Accounts", icon: "◉" },
  { id: "wallet", label: "Wallet", icon: "▱" },
  { id: "payments", label: "Pay a bill", icon: "↗" },
  { id: "notifications", label: "Notifications", icon: "◌" },
  { id: "reconciliation", label: "Reconciliation", icon: "⌁" },
];

export interface ToastMessage {
  id: number;
  text: string;
  tone: "success" | "error";
}

export default function App() {
  const [page, setPage] = useState<AppPage>("dashboard");
  const [actorId, setActorId] = useState(() => localStorage.getItem("paylink.actorId") || crypto.randomUUID());
  const [theme, setTheme] = useState(() => localStorage.getItem("paylink.theme") || "light");
  const [toast, setToast] = useState<ToastMessage | null>(null);

  useEffect(() => {
    localStorage.setItem("paylink.actorId", actorId);
  }, [actorId]);

  useEffect(() => {
    document.documentElement.dataset.theme = theme;
    localStorage.setItem("paylink.theme", theme);
  }, [theme]);

  useEffect(() => {
    if (!toast) return;
    const timer = window.setTimeout(() => setToast(null), 4200);
    return () => window.clearTimeout(timer);
  }, [toast]);

  const notify = (text: string, tone: ToastMessage["tone"] = "success") =>
    setToast({ id: Date.now(), text, tone });

  return (
    <div className="app-shell">
      <aside className="sidebar">
        <div className="brand">
          <div className="brand-mark">P</div>
          <div><strong>paylink</strong><span>OPERATIONS</span></div>
        </div>
        <p className="nav-caption">WORKSPACE</p>
        <nav aria-label="Main navigation">
          {navigation.map((item) => (
            <button
              className={`nav-item ${page === item.id ? "active" : ""}`}
              key={item.id}
              onClick={() => setPage(item.id)}
              aria-current={page === item.id ? "page" : undefined}
            >
              <span className="nav-icon" aria-hidden="true">{item.icon}</span>
              <span>{item.label}</span>
              {page === item.id && <span className="nav-indicator" />}
            </button>
          ))}
        </nav>
        <div className="sidebar-foot">
          <span className="service-dot" />
          <span>PayLink workspace</span>
        </div>
      </aside>

      <div className="app-main">
        <header className="topbar">
          <div className="topbar-context"><span className="context-dot" /> Payment operations <span className="slash">/</span> {navigation.find((item) => item.id === page)?.label}</div>
          <div className="topbar-actions">
            <label className="actor-select">
              <span>Acting as</span>
              <input
                aria-label="Acting as ID"
                value={actorId}
                onChange={(event) => setActorId(event.target.value)}
                title="This ID is sent as X-Actor-Id on administrative actions"
              />
            </label>
            <button className="icon-button theme-toggle" onClick={() => setTheme(theme === "light" ? "dark" : "light")} aria-label={`Switch to ${theme === "light" ? "dark" : "light"} mode`}>
              {theme === "light" ? "◐" : "☼"}
            </button>
            <div className="avatar" aria-hidden="true">OP</div>
          </div>
        </header>

        <main className="content-area">
          {page === "dashboard" && <DashboardScreen onNavigate={setPage} />}
          {page === "catalog" && <CatalogScreen actorId={actorId} notify={notify} />}
          {page === "accounts" && <AccountsScreen actorId={actorId} notify={notify} />}
          {page === "wallet" && <WalletScreen actorId={actorId} notify={notify} />}
          {page === "payments" && <PaymentsScreen actorId={actorId} notify={notify} />}
          {page === "notifications" && <NotificationsScreen actorId={actorId} notify={notify} />}
          {page === "reconciliation" && <ReconciliationScreen actorId={actorId} notify={notify} />}
        </main>
      </div>

      <nav className="mobile-nav" aria-label="Mobile navigation">
        {navigation.slice(0, 5).map((item) => (
          <button key={item.id} className={page === item.id ? "active" : ""} onClick={() => setPage(item.id)}>
            <span aria-hidden="true">{item.icon}</span><small>{item.label}</small>
          </button>
        ))}
        <button className="mobile-more" onClick={() => setPage(page === "notifications" ? "reconciliation" : "notifications")}>
          <span aria-hidden="true">•••</span><small>More</small>
        </button>
      </nav>

      {toast && (
        <div key={toast.id} className={`toast toast-${toast.tone}`} role={toast.tone === "error" ? "alert" : "status"}>
          <span className="toast-icon">{toast.tone === "success" ? "✓" : "!"}</span>
          {toast.text}
          <button aria-label="Dismiss notification" onClick={() => setToast(null)}>×</button>
        </div>
      )}
    </div>
  );
}
