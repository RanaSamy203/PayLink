const testOrigin = import.meta.env.MODE === "test" ? "http://localhost" : "";
const apiBaseUrl = import.meta.env.VITE_API_BASE_URL || `${testOrigin}/api`;
const notificationsBaseUrl = import.meta.env.VITE_NOTIFICATIONS_BASE_URL || `${apiBaseUrl}/notifications`;
const reconciliationBaseUrl = import.meta.env.VITE_RECONCILIATION_BASE_URL || `${apiBaseUrl}/reconciliation`;

export const healthUrls = {
  api: import.meta.env.VITE_API_HEALTH_URL || `${testOrigin}/health`,
  notifications: import.meta.env.VITE_NOTIFICATIONS_HEALTH_URL || `${testOrigin}/notifications-health`,
  reconciliation: import.meta.env.VITE_RECONCILIATION_HEALTH_URL || `${testOrigin}/reconciliation-health`,
};

export class ApiError extends Error {
  constructor(message: string, readonly status: number) {
    super(message);
    this.name = "ApiError";
  }
}

async function request<T>(
  baseUrl: string,
  path: string,
  init: RequestInit = {},
  actorId?: string,
): Promise<T> {
  const headers = new Headers(init.headers);
  if (init.body && !headers.has("Content-Type")) {
    headers.set("Content-Type", "application/json");
  }
  if (actorId) {
    headers.set("X-Actor-Id", actorId);
  }

  const response = await fetch(`${baseUrl}${path}`, { ...init, headers });
  if (response.status === 204) {
    return undefined as T;
  }

  const text = await response.text();
  let payload: unknown = text;
  if (text) {
    try {
      payload = JSON.parse(text) as unknown;
    } catch {
      payload = text;
    }
  }

  if (!response.ok) {
    const body = typeof payload === "object" && payload !== null
      ? payload as { error?: string; title?: string; details?: string[] }
      : undefined;
    const detail = body?.details?.length ? ` ${body.details.join(" ")}` : "";
    const message = body?.error || body?.title || (typeof payload === "string" && payload) || response.statusText;
    throw new ApiError(`${message}${detail}` || `Request failed (${response.status}).`, response.status);
  }

  return payload as T;
}

export function apiRequest<T>(path: string, init?: RequestInit, actorId?: string): Promise<T> {
  return request(apiBaseUrl, path, init, actorId);
}

export function notificationsRequest<T>(path: string, init?: RequestInit, actorId?: string): Promise<T> {
  return request(notificationsBaseUrl, path, init, actorId);
}

export function reconciliationRequest<T>(path: string, init?: RequestInit, actorId?: string): Promise<T> {
  return request(reconciliationBaseUrl, path, init, actorId);
}

export async function checkHealth(url: string): Promise<string> {
  const response = await fetch(url);
  const text = await response.text();
  if (!response.ok) {
    throw new ApiError(text || response.statusText || "Health check failed.", response.status);
  }
  return text.trim() || "Healthy";
}

export function jsonBody(value: unknown): string {
  return JSON.stringify(value);
}

export function formatMoney(amount: number): string {
  return new Intl.NumberFormat("en-EG", {
    style: "currency",
    currency: "EGP",
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  }).format(amount);
}

export function formatDate(value: string | null | undefined): string {
  if (!value) return "—";
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? value : date.toLocaleString();
}

export interface ServiceInfo {
  serviceId: string;
  serviceName: string;
  billerId: string;
  billerCode: string;
  protocol: string;
  baseUrl: string;
  timeoutSeconds: number;
  category: string;
  minAmount: number;
  maxAmount: number;
  supportsInquiry: boolean;
  feeRuleId: string | null;
  requiredFields: InputField[];
}

export interface InputField {
  name: string;
  label: string;
  validationRegex?: string | null;
  required: boolean;
}

export interface ServiceDto {
  id: string;
  billerId: string;
  name: string;
  category: string;
  minAmount: number;
  maxAmount: number;
  supportsInquiry: boolean;
  feeRuleId: string | null;
  active: boolean;
  inputFields: InputField[];
}

export interface BillerDto {
  id: string;
  code: string;
  name: string;
  protocol: string;
  baseUrl: string;
  timeoutSeconds: number;
  active: boolean;
  services: ServiceDto[];
}

export interface WalletBalance {
  available: number;
  held: number;
}

export interface LedgerEntry {
  id: string;
  walletId: string;
  paymentId: string | null;
  amount: number;
  bucket: string;
  entryType: string;
  description: string;
  operationKey: string;
  createdAt: string;
}

export interface PaymentDto {
  id: string;
  reference: string;
  customerId: string;
  serviceId: string;
  amount: number;
  fee: number;
  total: number;
  status: string;
  billerReference?: string | null;
  failureReason?: string | null;
  retryCount: number;
  nextRetryAt?: string | null;
  statusChanges?: PaymentStatusChange[];
}

export interface PaymentStatusChange {
  fromStatus: string | null;
  toStatus: string;
  eventName: string;
  reason?: string | null;
  changedAt?: string;
  createdAt?: string;
}

export interface NotificationItem {
  id: string;
  paymentId: string | null;
  channel: string;
  event: string;
  recipient: string;
  body: string;
  status: string;
  attempts: number;
  nextRetryAt: string | null;
  createdAt: string;
}

export interface ReconciliationReport {
  id: string;
  billerCode: string;
  settlementDate: string;
  status: string;
  matched: number;
  differences: number;
  error: string | null;
  createdAt: string;
}

export interface Difference {
  id: string;
  paymentReference: string | null;
  type: string;
  details: string;
  resolved: boolean;
}
