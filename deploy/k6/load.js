// Yuklama testi. Maqsad (PLAN.md): o'qish p95 < 50 ms, yozish p95 < 100 ms.
// docker run --rm -i --network host -e BASE=https://host -e EMAIL=... -e PASSWORD=... grafana/k6 run --insecure-skip-tls-verify - < load.js
// DIQQAT: faqat sinov muhitida (yozuv yaratadi).
import http from 'k6/http';
import { check, sleep } from 'k6';

const BASE = __ENV.BASE;
export const options = {
  scenarios: { users: { executor: 'ramping-vus', startVUs: 1, stages: [{ duration: '30s', target: 20 }, { duration: '2m', target: 20 }, { duration: '15s', target: 0 }] } },
  thresholds: { 'http_req_duration{kind:read}': ['p(95)<50'], 'http_req_duration{kind:write}': ['p(95)<100'], http_req_failed: ['rate<0.01'] },
};

// Bir marta kiramiz (login so'rovlari chegaralangan), cookie'lar barcha VU'larga beriladi.
export function setup() {
  const csrf = http.get(`${BASE}/api/v1/auth/csrf`).json('token');
  const headers = { 'Content-Type': 'application/json', 'X-CSRF-Token': csrf, Origin: BASE };
  const r = http.post(`${BASE}/api/v1/auth/login`, JSON.stringify({ email: __ENV.EMAIL, password: __ENV.PASSWORD }), { headers });
  check(r, { login: (x) => x.status === 200 }) || (() => { throw new Error(`login: ${r.status} ${r.body}`); })();
  const jar = http.cookieJar().cookiesForURL(`${BASE}/api/v1/auth/`);
  return { csrf, cookie: Object.entries(jar).map(([k, v]) => `${k}=${v[0]}`).join('; ') };
}

export default function (s) {
  const headers = { Cookie: s.cookie, 'X-CSRF-Token': s.csrf, Origin: BASE, 'Content-Type': 'application/json' };
  for (const path of ['customers', 'deals', 'tasks', 'notifications', 'analytics/dashboard-summary']) {
    check(http.get(`${BASE}/api/v1/${path}`, { headers, tags: { kind: 'read' } }), { read200: (r) => r.status === 200 });
  }
  if (Math.random() < 0.2) {
    check(http.post(`${BASE}/api/v1/tasks`, JSON.stringify({ title: 'k6' }), { headers, tags: { kind: 'write' } }), { created: (r) => r.status === 201 });
  }
  sleep(1);
}
