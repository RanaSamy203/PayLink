export const API_BASE_URL =
  import.meta.env.VITE_API_BASE_URL || 'http://localhost:5021';

async function request(path, options = {}) {
  const response = await fetch(`${API_BASE_URL}${path}`, {
    credentials: 'include',
    headers: {
      'Content-Type': 'application/json',
      ...(options.headers || {}),
    },
    ...options,
  });

  const text = await response.text();
  let data = null;
  if (text) {
    try {
      data = JSON.parse(text);
    } catch {
      data = text;
    }
  }

  if (!response.ok) {
    const message =
      data?.error ||
      data?.title ||
      (typeof data === 'string' ? data : 'The request could not be completed.');
    throw new Error(message);
  }

  return data;
}

export const api = {
  register: (body) => request('/api/auth/register', { method: 'POST', body: JSON.stringify(body) }),
  login: (body) => request('/api/auth/login', { method: 'POST', body: JSON.stringify(body) }),
  logout: () => request('/api/auth/logout', { method: 'POST', body: '{}' }),
  me: () => request('/api/customer/me'),
  dashboard: () => request('/api/customer/dashboard'),
  ledger: () => request('/api/customer/ledger'),
  topUp: (body) => request('/api/customer/top-ups', { method: 'POST', body: JSON.stringify(body) }),
  services: () => request('/api/catalog/services'),
  inquiry: (body) => request('/api/customer/inquiry', { method: 'POST', body: JSON.stringify(body) }),
  pay: (body) => request('/api/customer/payments', { method: 'POST', body: JSON.stringify(body) }),
  payments: () => request('/api/customer/payments'),
};
