import { useEffect, useState } from "react";
import { formatDate, formatMoney, jsonBody, reconciliationRequest, type Difference, type ReconciliationReport } from "../api";
import type { ToastMessage } from "../App";
import { DataTable, Field, Message, PageHeading, Panel, StatusBadge, TextInput } from "../components";

interface ReportDetails {
  report: ReconciliationReport;
  differences: Difference[];
}

interface PaymentSnapshot {
  reference: string;
  billerCode: string;
  amount: number;
  status: string;
  paymentDate: string;
  lastEventAt: string;
}

export function ReconciliationScreen({ actorId, notify }: { actorId: string; notify: (text: string, tone?: ToastMessage["tone"]) => void }) {
  const [reports, setReports] = useState<ReconciliationReport[]>([]);
  const [selected, setSelected] = useState<ReportDetails | null>(null);
  const [reference, setReference] = useState("");
  const [snapshot, setSnapshot] = useState<PaymentSnapshot | null>(null);
  const [billerCode, setBillerCode] = useState("");
  const [settlementDate, setSettlementDate] = useState(new Date().toISOString().slice(0, 10));
  const [csv, setCsv] = useState("reference,amount,status,date\n");
  const [reason, setReason] = useState("");
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");

  async function loadReports() {
    setLoading(true);
    setError("");
    try {
      setReports(await reconciliationRequest<ReconciliationReport[]>("/reports"));
    } catch (requestError) {
      const message = requestError instanceof Error ? requestError.message : "Reports could not be loaded.";
      setError(message);
      notify(message, "error");
    } finally {
      setLoading(false);
    }
  }

  useEffect(() => { void loadReports(); }, []);

  async function showReport(id: string) {
    setBusy(true);
    setError("");
    try {
      setSelected(await reconciliationRequest<ReportDetails>(`/reports/${id}`));
    } catch (requestError) {
      const message = requestError instanceof Error ? requestError.message : "Report details could not be loaded.";
      setError(message);
      notify(message, "error");
    } finally {
      setBusy(false);
    }
  }

  async function uploadSettlement(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setBusy(true);
    setError("");
    try {
      await reconciliationRequest(`/settlements/${encodeURIComponent(billerCode)}/${settlementDate}`, {
        method: "POST",
        headers: { "Content-Type": "text/csv" },
        body: csv,
      }, actorId);
      notify("Settlement file processed.");
      await loadReports();
    } catch (requestError) {
      const message = requestError instanceof Error ? requestError.message : "Settlement file could not be processed.";
      setError(message);
      notify(message, "error");
    } finally {
      setBusy(false);
    }
  }

  async function runScan() {
    setBusy(true);
    setError("");
    try {
      const result = await reconciliationRequest<{ processedFiles: number }>("/run", { method: "POST" }, actorId);
      notify(`Reconciliation scan complete · ${result.processedFiles} file(s) processed.`);
      await loadReports();
    } catch (requestError) {
      const message = requestError instanceof Error ? requestError.message : "Reconciliation scan failed.";
      setError(message);
      notify(message, "error");
    } finally {
      setBusy(false);
    }
  }

  async function resolveDifference(differenceId: string) {
    if (!reason.trim()) {
      setError("Enter a reason before resolving a difference.");
      return;
    }
    setBusy(true);
    setError("");
    try {
      await reconciliationRequest(`/differences/${differenceId}/resolve`, {
        method: "PUT",
        body: jsonBody({ reason }),
      }, actorId);
      setReason("");
      notify("Difference marked as reviewed.");
      if (selected) await showReport(selected.report.id);
      await loadReports();
    } catch (requestError) {
      const message = requestError instanceof Error ? requestError.message : "Difference could not be resolved.";
      setError(message);
      notify(message, "error");
    } finally {
      setBusy(false);
    }
  }

  async function lookupPayment(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setBusy(true);
    setError("");
    try {
      setSnapshot(await reconciliationRequest<PaymentSnapshot>(`/payments/${encodeURIComponent(reference.trim())}`));
    } catch (requestError) {
      const message = requestError instanceof Error ? requestError.message : "Payment was not found in reconciliation.";
      setError(message);
      setSnapshot(null);
      notify(message, "error");
    } finally {
      setBusy(false);
    }
  }

  return (
    <>
      <PageHeading eyebrow="SETTLEMENT OPERATIONS" title="Reconciliation" description="Review settlement reports, inspect differences and payment snapshots, or process a settlement file." action={<button className="button button-secondary" onClick={() => void runScan()} disabled={busy}>{busy ? <span className="spinner" /> : "▶ Run folder scan"}</button>} />
      {error && <Message tone="error">{error}</Message>}
      <div className="two-column-layout">
        <Panel title="Settlement reports" description="Latest 50 reports from the Reconciliation service." action={<button className="text-button" onClick={() => void loadReports()}>↻ Refresh</button>}>
          {loading ? <div className="table-loading">Loading reports…</div> : (
            <DataTable headers={["Date", "Biller", "Status", "Matched", "Differences", ""]} empty={reports.length === 0}>
              {reports.map((report) => <tr key={report.id}><td>{report.settlementDate}</td><td>{report.billerCode}</td><td><StatusBadge value={report.status} /></td><td>{report.matched}</td><td>{report.differences}</td><td><button className="text-button" onClick={() => void showReport(report.id)}>Details</button></td></tr>)}
            </DataTable>
          )}
        </Panel>
        <Panel title="Find payment snapshot" description="Search the event-derived payment record by reference.">
          <form className="inline-form" onSubmit={lookupPayment}>
            <Field label="Payment reference"><TextInput required value={reference} onChange={(event) => setReference(event.target.value)} placeholder="PL-YYYYMMDD-…" /></Field>
            <button className="button button-secondary" disabled={busy}>{busy ? <span className="spinner" /> : "Search"}</button>
          </form>
          {snapshot && <div className="snapshot-card"><div><strong>{snapshot.reference}</strong><StatusBadge value={snapshot.status} /></div><p>{snapshot.billerCode} · {formatMoney(snapshot.amount)}</p><small>Payment date {snapshot.paymentDate} · updated {formatDate(snapshot.lastEventAt)}</small></div>}
        </Panel>
      </div>

      {selected && (
        <Panel title={`Report details · ${selected.report.billerCode}`} description={`${selected.report.settlementDate} · created ${formatDate(selected.report.createdAt)}`} action={<button className="text-button" onClick={() => setSelected(null)}>Close</button>}>
          {selected.report.error && <Message tone="error">{selected.report.error}</Message>}
          <div className="report-metrics"><span><strong>{selected.report.matched}</strong> matched</span><span><strong>{selected.report.differences}</strong> differences</span><StatusBadge value={selected.report.status} /></div>
          <Field label="Resolution reason (required)"><TextInput value={reason} onChange={(event) => setReason(event.target.value)} placeholder="Reason for marking the difference reviewed" /></Field>
          <DataTable headers={["Payment reference", "Difference", "Details", "Review"]} empty={selected.differences.length === 0}>
            {selected.differences.map((difference) => <tr key={difference.id}><td>{difference.paymentReference || "—"}</td><td>{difference.type}</td><td>{difference.details}</td><td>{difference.resolved ? <StatusBadge value="Resolved" /> : <button className="text-button" disabled={busy} onClick={() => void resolveDifference(difference.id)}>Mark reviewed</button>}</td></tr>)}
          </DataTable>
        </Panel>
      )}

      <Panel title="Process settlement CSV" description="Upload the CSV text using the backend contract: reference,amount,status,date.">
        <form className="settlement-form" onSubmit={uploadSettlement}>
          <div className="form-row">
            <Field label="Biller code"><TextInput required value={billerCode} onChange={(event) => setBillerCode(event.target.value.toUpperCase())} placeholder="ELECTROCO" /></Field>
            <Field label="Settlement date"><TextInput required type="date" value={settlementDate} onChange={(event) => setSettlementDate(event.target.value)} /></Field>
          </div>
          <Field label="CSV content"><textarea rows={5} value={csv} onChange={(event) => setCsv(event.target.value)} /></Field>
          <button className="button button-primary" disabled={busy}>{busy ? <span className="spinner" /> : "Process settlement"}</button>
        </form>
      </Panel>
      <p className="api-hint">API: <code>GET /api/reconciliation/reports</code>, <code>POST /api/reconciliation/settlements/&#123;billerCode&#125;/&#123;date&#125;</code>, <code>POST /api/reconciliation/run</code>, <code>PUT /api/reconciliation/differences/&#123;id&#125;/resolve</code>, <code>GET /api/reconciliation/payments/&#123;reference&#125;</code></p>
    </>
  );
}
