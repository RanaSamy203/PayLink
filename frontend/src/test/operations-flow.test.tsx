import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { describe, expect, it, vi } from "vitest";
import App from "../App";
import { server } from "./server";

const customerId = "11111111-1111-4111-8111-111111111111";
const walletId = "22222222-2222-4222-8222-222222222222";
const serviceId = "33333333-3333-4333-8333-333333333333";

describe("operations flow", () => {
  it("creates an account, retries an idempotent top-up, verifies the customer, then submits a bill payment", async () => {
    const user = userEvent.setup();
    let available = 0;
    let held = 0;
    let topUpCalls = 0;
    const topUpKeys: string[] = [];
    let verificationBody: Record<string, unknown> | undefined;
    let paymentBody: Record<string, unknown> | undefined;

    vi.spyOn(crypto, "randomUUID").mockReturnValue("44444444-4444-4444-8444-444444444444");
    server.use(
      http.get("http://localhost/health", () => new HttpResponse("Healthy")),
      http.get("http://localhost/notifications-health", () => new HttpResponse("Healthy")),
      http.get("http://localhost/reconciliation-health", () => new HttpResponse("Healthy")),
      http.post("http://localhost/api/accounts/customers", async ({ request }) => {
        expect(await request.json()).toEqual({ fullName: "Amira Hassan", phone: "+201000000000" });
        return HttpResponse.json({ id: customerId, walletId });
      }),
      http.get(`http://localhost/api/wallets/${walletId}`, () => HttpResponse.json({ available, held })),
      http.get(`http://localhost/api/wallets/${walletId}/ledger`, () => HttpResponse.json(
        available
          ? [{ id: "ledger-1", walletId, paymentId: null, amount: 1000, bucket: "Available", entryType: "TopUp", description: "Wallet top-up", createdAt: "2026-01-01T10:00:00Z" }]
          : [],
      )),
      http.post(`http://localhost/api/wallets/${walletId}/top-ups`, async ({ request }) => {
        const body = await request.json() as { amount: number; idempotencyKey: string };
        expect(body.amount).toBe(1000);
        topUpKeys.push(body.idempotencyKey);
        topUpCalls++;
        if (topUpCalls === 1) {
          available += body.amount;
          return HttpResponse.json({ error: "Simulated response interruption" }, { status: 500 });
        }
        return HttpResponse.json({ available, held });
      }),
      http.get(`http://localhost/api/accounts/customers/${customerId}`, () => HttpResponse.json({
        id: customerId, walletId, fullName: "Amira Hassan", phone: "+201000000000", verificationLevel: "Basic", status: "Active",
      })),
      http.put(`http://localhost/api/accounts/customers/${customerId}/verification`, async ({ request }) => {
        expect(request.headers.get("X-Actor-Id")).toBe("44444444-4444-4444-8444-444444444444");
        verificationBody = await request.json() as Record<string, unknown>;
        return HttpResponse.json({
          id: customerId, walletId, fullName: "Amira Hassan", phone: "+201000000000", verificationLevel: "Verified", status: "Active",
        });
      }),
      http.get("http://localhost/api/catalog/services", () => HttpResponse.json([{
        serviceId, serviceName: "Electricity", billerId: "biller-1", billerCode: "ELECTROCO", protocol: "RestJson",
        baseUrl: "https://example.test", timeoutSeconds: 10, category: "Electricity", minAmount: 5, maxAmount: 10000,
        supportsInquiry: false, feeRuleId: null, requiredFields: [{ name: "meter_number", label: "Meter number", required: true }],
      }])),
      http.post("http://localhost/api/payments", async ({ request }) => {
        paymentBody = await request.json() as Record<string, unknown>;
        available = 0;
        held = 0;
        return HttpResponse.json({
          id: "payment-1", reference: "PL-20260101-abc", customerId, serviceId, amount: 1000,
          fee: 0, total: 1000, status: "COMPLETED", retryCount: 0,
        });
      }),
    );

    render(<App />);

    const navigate = async (label: string) => {
      await user.click(within(screen.getByRole("navigation", { name: "Main navigation" }))
        .getByRole("button", { name: new RegExp(label, "i") }));
    };

    await navigate("Accounts");
    await user.type(screen.getByLabelText("Full name"), "Amira Hassan");
    await user.type(screen.getByLabelText("Phone number"), "+201000000000");
    await user.click(screen.getByRole("button", { name: "＋ Create customer" }));
    expect(await screen.findByText(/Customer created/)).toBeInTheDocument();

    await navigate("Wallet");
    await user.type(screen.getByLabelText("Wallet ID"), walletId);
    await user.click(screen.getByRole("button", { name: "View wallet" }));
    await screen.findByText(/Available balance/);
    await user.click(screen.getByRole("button", { name: "＋ Top up wallet" }));
    expect(await screen.findByText("Simulated response interruption")).toBeInTheDocument();
    expect(screen.getByText(/Retry to reuse the same idempotency key/)).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Retry top-up" }));
    await waitFor(() => expect(topUpCalls).toBe(2));
    expect(topUpKeys[0]).toBeTruthy();
    expect(topUpKeys[1]).toBe(topUpKeys[0]);
    await waitFor(() => expect(screen.getAllByText((text) => text.includes("1,000.00")).length).toBeGreaterThan(0));
    expect(await screen.findByText("Wallet top-up")).toBeInTheDocument();

    await navigate("Accounts");
    await user.clear(screen.getByLabelText("Customer ID"));
    await user.type(screen.getByLabelText("Customer ID"), customerId);
    await user.click(screen.getByRole("button", { name: "Load profile" }));
    await screen.findByText("Amira Hassan");
    await user.selectOptions(screen.getByLabelText("Verification level"), "Verified");
    await user.type(screen.getByPlaceholderText("Reason for the change"), "Identity documents checked");
    await user.click(screen.getByRole("button", { name: "Update verification" }));
    await waitFor(() => expect(verificationBody).toEqual({ level: "Verified", reason: "Identity documents checked" }));

    await navigate("Pay a bill");
    await user.selectOptions(await screen.findByLabelText("Biller service"), serviceId);
    await user.type(screen.getByLabelText("Customer ID"), customerId);
    await user.type(screen.getByLabelText("Meter number"), "MTR-500");
    await user.clear(screen.getByLabelText("Amount (EGP)"));
    await user.type(screen.getByLabelText("Amount (EGP)"), "1000");
    await user.click(screen.getByRole("button", { name: "Submit payment" }));
    expect(await screen.findByText("COMPLETED")).toBeInTheDocument();
    await waitFor(() => expect(paymentBody).toMatchObject({
      customerId, serviceId, billAccountRef: "MTR-500", amount: 1000,
      idempotencyKey: "44444444-4444-4444-8444-444444444444",
    }));

    await navigate("Wallet");
    await user.type(screen.getByLabelText("Wallet ID"), walletId);
    await user.click(screen.getByRole("button", { name: "View wallet" }));
    await waitFor(() => {
      const availableCard = screen.getByText("Available").closest<HTMLElement>(".balance-card");
      expect(within(availableCard!).getByText((text) => text.includes("0.00"))).toBeInTheDocument();
    });
    expect(screen.getByText("Held balance")).toBeInTheDocument();
  }, 20_000);
});
