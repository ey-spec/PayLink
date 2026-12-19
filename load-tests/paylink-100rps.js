// k6 load test for §3.3 Performance NFR:
// "100 payments per second sustained for 1 minute against the mock billers"
//
// Usage (with `docker compose up --build` running):
//   k6 run load-tests/paylink-100rps.js

import http from 'k6/http';
import { check } from 'k6';
import { uuidv4 } from 'https://jslib.k6.io/k6-utils/1.4.0/index.js';

const BASE_URL = __ENV.BASE_URL || 'http://localhost:8080';

export const options = {
  scenarios: {
    sustained_100_rps: {
      executor: 'constant-arrival-rate',
      rate: 100,
      timeUnit: '1s',
      duration: '1m',
      preAllocatedVUs: 50,
      maxVUs: 200,
    },
  },
  thresholds: {
    http_req_failed: ['rate<0.01'], // < 1% errors
    http_req_duration: ['p(95)<1500'], // 95% of requests under 1.5s
  },
};

export function setup() {
  const phone = `010${Math.floor(10000000 + Math.random() * 89999999)}`;
  const password = 'LoadTestPassword123!';

  http.post(`${BASE_URL}/api/v1/auth/register`, JSON.stringify({
    phone,
    name: 'k6 Load Tester',
    password,
  }), { headers: { 'Content-Type': 'application/json' } });

  const loginRes = http.post(`${BASE_URL}/api/v1/auth/login`, JSON.stringify({
    phone,
    password,
  }), { headers: { 'Content-Type': 'application/json' } });

  const token = loginRes.json('token');
  const authHeaders = {
    'Content-Type': 'application/json',
    Authorization: `Bearer ${token}`,
  };

  // Top up wallet with enough funds for > 6,000 payments
  http.post(`${BASE_URL}/api/v1/wallets/me/topups/card`, JSON.stringify({
    cardToken: 'tok_load_test',
    amount: 5000000.00,
  }), { headers: authHeaders });

  // Pick an active service (e.g. TopUpNet or ElectroCo)
  const billersRes = http.get(`${BASE_URL}/api/v1/billers`, { headers: authHeaders });
  const billers = billersRes.json();
  const serviceId = billers?.[0]?.services?.[0]?.id;

  return { token, serviceId };
}

export default function (data) {
  if (!data.token || !data.serviceId) {
    return;
  }

  const res = http.post(`${BASE_URL}/api/v1/payments`, JSON.stringify({
    serviceId: data.serviceId,
    amount: 10.00,
    inputValues: { phone: '01012345678' },
  }), {
    headers: {
      'Content-Type': 'application/json',
      Authorization: `Bearer ${data.token}`,
      'Idempotency-Key': uuidv4(),
    },
  });

  check(res, {
    'status is 201 or 200': (r) => r.status === 201 || r.status === 200,
  });
}
