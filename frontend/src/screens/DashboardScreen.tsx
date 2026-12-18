import { useEffect, useState } from "react";
import { checkHealth, healthUrls } from "../api";
import type { AppPage } from "../App";
import { PageHeading, Panel, StatusBadge } from "../components";

type HealthState = { state: "checking" | "online" | "offline"; detail?: string };

export function DashboardScreen({ onNavigate }: { onNavigate: (page: AppPage) => void }) {
  const [health, setHealth] = useState<Record<string, HealthState>>({
    api: { state: "checking" },
    notifications: { state: "checking" },
    reconciliation: { state: "checking" },
  });

  useEffect(() => {
    let active = true;
    const services = Object.entries(healthUrls);
    void Promise.all(services.map(async ([name, url]) => {
      try {
        const detail = await checkHealth(url);
        if (active) setHealth((current) => ({ ...current, [name]: { state: "online", detail } }));
      } catch (error) {
        if (active) setHealth((current) => ({
          ...current,
          [name]: { state: "offline", detail: error instanceof Error ? error.message : "Unable to reach service" },
        }));
      }
    }));
    return () => { active = false; };
  }, []);

  const shortcuts: { page: AppPage; title: string; detail: string; symbol: string }[] = [
    { page: "catalog", title: "Browse billers", detail: "Manage services and availability", symbol: "▦" },
    { page: "accounts", title: "Create an account", detail: "Customers, agents and verification", symbol: "◉" },
    { page: "wallet", title: "Manage a wallet", detail: "Balance, top-ups and ledger", symbol: "▱" },
    { page: "payments", title: "Pay a bill", detail: "Start a payment or check its status", symbol: "↗" },
  ];

  return (
    <>
      <PageHeading eyebrow="OPERATIONS CENTER" title="Good day, operator" description="Your PayLink service overview and daily workflows." action={<span className="date-chip">{new Date().toLocaleDateString(undefined, { weekday: "long", month: "short", day: "numeric" })}</span>} />
      <div className="welcome-banner">
        <div className="welcome-copy">
          <span className="banner-label">PAYLINK · LIVE OPERATIONS</span>
          <h2>Payments, made clear.</h2>
          <p>Manage billers, accounts, wallets and customer payment activity from one workspace.</p>
        </div>
        <div className="banner-graphic" aria-hidden="true">
          <div className="graphic-orbit orbit-one" /><div className="graphic-orbit orbit-two" />
          <div className="graphic-card"><span>PAYLINK</span><strong>EGP</strong><i>••••  2084</i></div>
          <div className="graphic-dot dot-a" /><div className="graphic-dot dot-b" /><div className="graphic-dot dot-c" />
        </div>
      </div>

      <div className="section-title-row">
        <div><p className="eyebrow">PLATFORM STATUS</p><h2>Service health</h2></div>
        <span className="muted">Live endpoint checks</span>
      </div>
      <div className="health-grid">
        {Object.entries(health).map(([name, value]) => (
          <article className="health-card" key={name}>
            <div className={`health-symbol ${value.state}`} aria-hidden="true">{name === "api" ? "⌘" : name === "notifications" ? "◌" : "⌁"}</div>
            <div className="health-meta">
              <span className="health-name">{name === "api" ? "Core API" : name[0].toUpperCase() + name.slice(1)}</span>
              <small>{value.state === "checking" ? "Checking connection…" : value.state === "online" ? value.detail : value.detail}</small>
            </div>
            <StatusBadge value={value.state === "online" ? "Online" : value.state === "checking" ? "Checking" : "Offline"} />
          </article>
        ))}
      </div>

      <div className="section-title-row shortcut-heading">
        <div><p className="eyebrow">QUICK ACCESS</p><h2>Jump into your workflow</h2></div>
      </div>
      <div className="shortcut-grid">
        {shortcuts.map((shortcut) => (
          <button className="shortcut-card" key={shortcut.page} onClick={() => onNavigate(shortcut.page)}>
            <span className="shortcut-symbol">{shortcut.symbol}</span>
            <span><strong>{shortcut.title}</strong><small>{shortcut.detail}</small></span>
            <span className="shortcut-arrow" aria-hidden="true">↗</span>
          </button>
        ))}
      </div>

      <Panel title="Operations note" description="The dashboard checks the API, Notifications and Reconciliation health endpoints separately.">
        <p className="muted body-copy">This workspace uses the backend’s current API contracts. Payment Processing routes are declared in the codebase but are not registered by the API host.</p>
      </Panel>
    </>
  );
}
