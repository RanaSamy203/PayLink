import { useEffect, useMemo, useState } from "react";
import {
  apiRequest,
  formatMoney,
  jsonBody,
  type BillerDto,
  type InputField,
  type ServiceInfo,
  type ServiceDto,
} from "../api";
import type { ToastMessage } from "../App";
import { DataTable, EmptyState, Field, Message, PageHeading, Panel, SelectInput, StatusBadge, TextInput } from "../components";

const protocols = ["RestJson", "SoapXml", "AsyncRest", "BatchCsv"];
const categories = ["Electricity", "Water", "Mobile", "Internet"];
const defaultFields = JSON.stringify([{ name: "account_number", label: "Account number", validationRegex: "", required: true }], null, 2);

export function CatalogScreen({ actorId, notify }: { actorId: string; notify: (text: string, tone?: ToastMessage["tone"]) => void }) {
  const [services, setServices] = useState<ServiceInfo[]>([]);
  const [billers, setBillers] = useState<BillerDto[]>([]);
  const [billerSearch, setBillerSearch] = useState("");
  const [search, setSearch] = useState("");
  const [billerFilter, setBillerFilter] = useState("all");
  const [categoryFilter, setCategoryFilter] = useState("all");
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [billerEditId, setBillerEditId] = useState("");
  const [serviceEditId, setServiceEditId] = useState("");
  const [billerId, setBillerId] = useState("");
  const [billerCode, setBillerCode] = useState("");
  const [billerName, setBillerName] = useState("");
  const [protocol, setProtocol] = useState("RestJson");
  const [baseUrl, setBaseUrl] = useState("https://");
  const [timeoutSeconds, setTimeoutSeconds] = useState("10");
  const [billerReason, setBillerReason] = useState("");
  const [serviceName, setServiceName] = useState("");
  const [category, setCategory] = useState("Electricity");
  const [minAmount, setMinAmount] = useState("1");
  const [maxAmount, setMaxAmount] = useState("10000");
  const [supportsInquiry, setSupportsInquiry] = useState(true);
  const [feeRuleId, setFeeRuleId] = useState("");
  const [inputFields, setInputFields] = useState(defaultFields);
  const [serviceReason, setServiceReason] = useState("");
  const [statusReason, setStatusReason] = useState("");

  async function loadCatalog() {
    setLoading(true);
    setError("");
    try {
      const [activeServices, allBillers] = await Promise.all([
        apiRequest<ServiceInfo[]>("/catalog/services"),
        apiRequest<BillerDto[]>("/admin/catalog/billers"),
      ]);
      setServices(activeServices);
      setBillers(allBillers);
    } catch (requestError) {
      const message = requestError instanceof Error ? requestError.message : "Catalog could not be loaded.";
      setError(message);
      notify(message, "error");
    } finally {
      setLoading(false);
    }
  }

  useEffect(() => { void loadCatalog(); }, []);

  const filteredServices = useMemo(() => services.filter((service) => {
    const matchesText = `${service.serviceName} ${service.billerCode}`.toLowerCase().includes(search.toLowerCase());
    const matchesBiller = billerFilter === "all" || service.billerCode === billerFilter;
    const matchesCategory = categoryFilter === "all" || service.category === categoryFilter;
    return matchesText && matchesBiller && matchesCategory;
  }), [services, search, billerFilter, categoryFilter]);

  const allAdminServices = billers.flatMap((biller) => biller.services.map((service) => ({ ...service, billerName: biller.name })));
  const filteredBillers = billers.filter((biller) => `${biller.name} ${biller.code}`.toLowerCase().includes(billerSearch.toLowerCase()));

  function startBillerEdit(biller: BillerDto) {
    setBillerEditId(biller.id);
    setBillerCode(biller.code);
    setBillerName(biller.name);
    setProtocol(biller.protocol);
    setBaseUrl(biller.baseUrl);
    setTimeoutSeconds(String(biller.timeoutSeconds));
  }

  function startServiceEdit(service: ServiceDto) {
    setServiceEditId(service.id);
    setBillerId(service.billerId);
    setServiceName(service.name);
    setCategory(service.category);
    setMinAmount(String(service.minAmount));
    setMaxAmount(String(service.maxAmount));
    setSupportsInquiry(service.supportsInquiry);
    setFeeRuleId(service.feeRuleId || "");
    setInputFields(JSON.stringify(service.inputFields, null, 2));
  }

  async function submitBiller(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setBusy(true);
    setError("");
    const body = billerEditId
      ? { name: billerName, protocol, baseUrl, timeoutSeconds: Number(timeoutSeconds), reason: billerReason || null }
      : { code: billerCode, name: billerName, protocol, baseUrl, timeoutSeconds: Number(timeoutSeconds), reason: billerReason || null };
    try {
      await apiRequest(billerEditId ? `/admin/catalog/billers/${billerEditId}` : "/admin/catalog/billers", {
        method: billerEditId ? "PUT" : "POST",
        body: jsonBody(body),
      }, actorId);
      notify(billerEditId ? "Biller updated." : "Biller created.");
      setBillerEditId("");
      setBillerCode("");
      setBillerName("");
      setBillerReason("");
      await loadCatalog();
    } catch (requestError) {
      const message = requestError instanceof Error ? requestError.message : "Biller change failed.";
      setError(message);
      notify(message, "error");
    } finally {
      setBusy(false);
    }
  }

  async function submitService(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setBusy(true);
    setError("");
    let fields: InputField[];
    try {
      fields = JSON.parse(inputFields) as InputField[];
      if (!Array.isArray(fields)) throw new Error("Input fields must be a JSON array.");
    } catch (parseError) {
      setBusy(false);
      setError(parseError instanceof Error ? parseError.message : "Input fields JSON is invalid.");
      return;
    }
    const body = {
      name: serviceName,
      category,
      minAmount: Number(minAmount),
      maxAmount: Number(maxAmount),
      supportsInquiry,
      feeRuleId: feeRuleId.trim() || null,
      inputFields: fields,
      reason: serviceReason.trim() || null,
    };
    const path = serviceEditId
      ? `/admin/catalog/services/${serviceEditId}`
      : `/admin/catalog/billers/${billerId}/services`;
    try {
      await apiRequest(path, { method: serviceEditId ? "PUT" : "POST", body: jsonBody(body) }, actorId);
      notify(serviceEditId ? "Service updated." : "Service created.");
      setServiceEditId("");
      setServiceName("");
      setServiceReason("");
      setInputFields(defaultFields);
      await loadCatalog();
    } catch (requestError) {
      const message = requestError instanceof Error ? requestError.message : "Service change failed.";
      setError(message);
      notify(message, "error");
    } finally {
      setBusy(false);
    }
  }

  async function toggleStatus(kind: "billers" | "services", id: string, active: boolean) {
    if (!statusReason.trim()) {
      setError("A reason is required before changing status.");
      return;
    }
    setBusy(true);
    setError("");
    try {
      await apiRequest(`/admin/catalog/${kind}/${id}/status`, {
        method: "PUT",
        body: jsonBody({ active: !active, reason: statusReason }),
      }, actorId);
      notify(`${kind === "billers" ? "Biller" : "Service"} ${active ? "disabled" : "enabled"}.`);
      setStatusReason("");
      await loadCatalog();
    } catch (requestError) {
      const message = requestError instanceof Error ? requestError.message : "Status update failed.";
      setError(message);
      notify(message, "error");
    } finally {
      setBusy(false);
    }
  }

  return (
    <>
      <PageHeading eyebrow="BILLER NETWORK" title="Catalog" description="Browse active services and manage billers, service definitions and availability." action={<button className="button button-secondary" onClick={() => void loadCatalog()} disabled={loading}>↻ Refresh</button>} />
      {error && <Message tone="error">{error}</Message>}
      <Panel title="Active services" description="Customer-facing catalog from GET /api/catalog/services.">
        <div className="filter-row">
          <Field label="Search"><TextInput value={search} onChange={(event) => setSearch(event.target.value)} placeholder="Service or biller" /></Field>
          <Field label="Biller">
            <SelectInput value={billerFilter} onChange={(event) => setBillerFilter(event.target.value)}>
              <option value="all">All billers</option>{billers.map((biller) => <option value={biller.code} key={biller.id}>{biller.name}</option>)}
            </SelectInput>
          </Field>
          <Field label="Category">
            <SelectInput value={categoryFilter} onChange={(event) => setCategoryFilter(event.target.value)}>
              <option value="all">All categories</option>{categories.map((value) => <option key={value}>{value}</option>)}
            </SelectInput>
          </Field>
        </div>
        {loading ? <div className="table-loading">Loading catalog…</div> : (
          filteredServices.length ? (
            <div className="service-grid">
              {filteredServices.map((service) => (
                <article className="service-card" key={service.serviceId}>
                  <div className={`service-monogram ${service.category.toLowerCase()}`}>{service.billerCode.slice(0, 2)}</div>
                  <div className="service-content">
                    <div className="service-title"><strong>{service.serviceName}</strong><StatusBadge value={service.supportsInquiry ? "Inquiry" : "Direct pay"} /></div>
                    <span className="muted">{service.billerCode} <span className="dot-separator">·</span> {service.category}</span>
                    <p className="service-range">{formatMoney(service.minAmount)} <span>to</span> {formatMoney(service.maxAmount)}</p>
                    <small>{service.requiredFields.map((field) => field.label).join(" · ") || "No input fields"}</small>
                  </div>
                </article>
              ))}
            </div>
          ) : <EmptyState>No active services match these filters.</EmptyState>
        )}
      </Panel>

      <Panel title="Biller administration" description="Create, edit and enable or disable catalog billers.">
        <div className="two-column-layout admin-layout">
          <form className="form-stack" onSubmit={submitBiller}>
            <h3>{billerEditId ? "Edit biller" : "Create biller"}</h3>
            {!billerEditId && <Field label="Biller code"><TextInput required maxLength={50} value={billerCode} onChange={(event) => setBillerCode(event.target.value.toUpperCase())} placeholder="ELECTROCO" /></Field>}
            <Field label="Name"><TextInput required maxLength={200} value={billerName} onChange={(event) => setBillerName(event.target.value)} placeholder="Biller name" /></Field>
            <div className="form-row">
              <Field label="Protocol"><SelectInput value={protocol} onChange={(event) => setProtocol(event.target.value)}>{protocols.map((value) => <option key={value}>{value}</option>)}</SelectInput></Field>
              <Field label="Timeout (seconds)"><TextInput required type="number" min="1" max="120" value={timeoutSeconds} onChange={(event) => setTimeoutSeconds(event.target.value)} /></Field>
            </div>
            <Field label="Base URL"><TextInput required type="url" value={baseUrl} onChange={(event) => setBaseUrl(event.target.value)} placeholder="https://api.example.com" /></Field>
            <Field label="Reason (optional)"><TextInput value={billerReason} onChange={(event) => setBillerReason(event.target.value)} /></Field>
            <div className="button-row"><button className="button button-primary" disabled={busy}>{busy ? <span className="spinner" /> : billerEditId ? "Save biller" : "Create biller"}</button>{billerEditId && <button type="button" className="button button-quiet" onClick={() => setBillerEditId("")}>Cancel edit</button>}</div>
          </form>
          <div className="admin-list">
            <div className="admin-list-heading"><h3>Registered billers <span className="count-badge">{filteredBillers.length}</span></h3><input aria-label="Filter billers" value={billerSearch} onChange={(event) => setBillerSearch(event.target.value)} placeholder="Filter by name or code" /></div>
            {filteredBillers.length === 0 ? <EmptyState>No billers match this filter.</EmptyState> : filteredBillers.map((biller) => (
              <div className="admin-list-item" key={biller.id}>
                <span className="service-monogram">{biller.code.slice(0, 2)}</span>
                <div className="admin-item-main"><strong>{biller.name}</strong><small>{biller.code} · {biller.protocol}</small></div>
                <StatusBadge value={biller.active ? "Active" : "Inactive"} />
                <button className="text-button" onClick={() => startBillerEdit(biller)}>Edit</button>
                <button className="text-button" disabled={busy} onClick={() => void toggleStatus("billers", biller.id, biller.active)}>{biller.active ? "Disable" : "Enable"}</button>
              </div>
            ))}
          </div>
        </div>
      </Panel>

      <Panel title="Service administration" description="Service endpoints accept the catalog DTO fields, including input field definitions.">
        <div className="two-column-layout admin-layout">
          <form className="form-stack" onSubmit={submitService}>
            <h3>{serviceEditId ? "Edit service" : "Create service"}</h3>
            <Field label="Biller">
              <SelectInput required value={billerId} onChange={(event) => setBillerId(event.target.value)} disabled={Boolean(serviceEditId)}>
                <option value="">Select a biller</option>{billers.map((biller) => <option value={biller.id} key={biller.id}>{biller.name}</option>)}
              </SelectInput>
            </Field>
            <Field label="Service name"><TextInput required maxLength={200} value={serviceName} onChange={(event) => setServiceName(event.target.value)} /></Field>
            <div className="form-row">
              <Field label="Category"><SelectInput value={category} onChange={(event) => setCategory(event.target.value)}>{categories.map((value) => <option key={value}>{value}</option>)}</SelectInput></Field>
              <Field label="Fee rule ID (optional)"><TextInput value={feeRuleId} onChange={(event) => setFeeRuleId(event.target.value)} placeholder="GUID" /></Field>
            </div>
            <div className="form-row">
              <Field label="Minimum amount (EGP)"><TextInput required type="number" min="0.01" step="0.01" value={minAmount} onChange={(event) => setMinAmount(event.target.value)} /></Field>
              <Field label="Maximum amount (EGP)"><TextInput required type="number" min="0.01" step="0.01" value={maxAmount} onChange={(event) => setMaxAmount(event.target.value)} /></Field>
            </div>
            <label className="check-field"><input type="checkbox" checked={supportsInquiry} onChange={(event) => setSupportsInquiry(event.target.checked)} /> Supports bill inquiry</label>
            <Field label="Input fields (JSON)" hint='Each item: name, label, validationRegex (optional), required.'><textarea rows={5} value={inputFields} onChange={(event) => setInputFields(event.target.value)} /></Field>
            <Field label="Reason (optional)"><TextInput value={serviceReason} onChange={(event) => setServiceReason(event.target.value)} /></Field>
            <div className="button-row"><button className="button button-primary" disabled={busy || billers.length === 0}>{busy ? <span className="spinner" /> : serviceEditId ? "Save service" : "Create service"}</button>{serviceEditId && <button type="button" className="button button-quiet" onClick={() => setServiceEditId("")}>Cancel edit</button>}</div>
          </form>
          <div>
            <Field label="Reason for status change"><TextInput value={statusReason} onChange={(event) => setStatusReason(event.target.value)} placeholder="Required to enable or disable" /></Field>
            <DataTable headers={["Service", "Biller", "Status", "Actions"]} empty={allAdminServices.length === 0}>
              {allAdminServices.map((service) => (
                <tr key={service.id}>
                  <td>{service.name}<small className="table-subtext">{service.category}</small></td>
                  <td>{service.billerName}</td>
                  <td><StatusBadge value={service.active ? "Active" : "Inactive"} /></td>
                  <td><div className="table-actions"><button className="text-button" onClick={() => startServiceEdit(service)}>Edit</button><button className="text-button" disabled={busy} onClick={() => void toggleStatus("services", service.id, service.active)}>{service.active ? "Disable" : "Enable"}</button></div></td>
                </tr>
              ))}
            </DataTable>
          </div>
        </div>
      </Panel>
    </>
  );
}
