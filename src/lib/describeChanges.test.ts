import { describe, expect, it } from 'vitest';
import { changeValue, csvValue, describeChanges, fieldLabel, statusLabel } from './i18n-util';

const dict: Record<string, string> = {
  'f.title': 'Sarlavha', 'f.priority': 'Muhimlik', 'f.due_date': 'Muddat', 'f.customer_id': 'Mijoz', 'f.email': 'Email',
  'f.role_id': 'Rol', 'f.rate': 'Kurs', 'chg.fields': 'Maydonlar: {list}', 'chg.role.a4': 'Sotuvchi', 'chg.v.own-org': "o'z korxonasi", 'chg.v.all': 'hammasi', 'chg.v.own': "o'ziniki", 'chg.v.false': "yo'q", 'f.enabled': 'Yoqilgan',
  'f.trigger': 'Hodisa', 'chg.v.deal.won': 'bitim yutilganda', 'f.status': 'Holat', 'chg.v.Approved': 'tasdiqlandi', 'chg.v.customers': 'mijozlar', 'perm.v.read': "ko'rish",
  'f.permissions': 'Ruxsatlar', 'f.scopes': 'Ruxsatlar', 'f.effective_from': 'Amal qilish boshlanishi', 'f.config': 'Sozlamalar', 'chg.v.autoLead': "qo'ng'iroqdan lid",
};
const t = (k: string, p?: Record<string, string | number>) => (dict[k] ?? k).replace(/\{(\w+)\}/g, (_, n) => String(p?.[n] ?? ''));

describe('describeChanges', () => {
  it('lists changed fields with translated labels (camelCase from the API)', () => {
    expect(describeChanges(t, { fields: ['title', 'priority', 'dueDate', 'customerId'] })).toBe('Maydonlar: Sarlavha, Muhimlik, Muddat, Mijoz');
  });
  it('shows from → to and hides ids it cannot name', () => {
    expect(describeChanges(t, { to: 'Yutildi', from: 'Muzokara', lostReasonId: null })).toBe('Muzokara → Yutildi');
    expect(describeChanges(t, { from: '3ed65c9d-c224-423d-aacb-8634ad0213fd', to: 'e61eb037-46c4-4090-966e-f18b3863ac18' })).toBe('');
    expect(describeChanges(t, { from: '3ed65c9d-c224-423d-aacb-8634ad0213fd', to: 'e61eb037-46c4-4090-966e-f18b3863ac18' },
      (id) => (id.startsWith('3ed') ? 'Ali' : 'Vali'))).toBe('Ali → Vali');
  });
  it('names system roles, drops internal ids and empty values', () => {
    expect(describeChanges(t, { email: 'a@b.uz', roleId: '00000000-0000-0000-0000-0000000000a4', inviteId: 'df41346d-b835-4259-b29c-d94c37ea6043' }))
      .toBe('Email: a@b.uz · Rol: Sotuvchi');
    expect(describeChanges(t, {})).toBe('');
    expect(describeChanges(t, null)).toBe('');
  });
  it('translates known values and formats numbers', () => {
    expect(describeChanges(t, { source: 'own-org' })).toBe("source: o'z korxonasi");
    expect(describeChanges(t, { rate: 13000 })).toBe(`Kurs: ${(13000).toLocaleString()}`);
  });
  it('never emits raw JSON for nested objects', () => {
    const s = describeChanges(t, { name: 'X', permissions: { 'customers.read': 'own' } });
    expect(s).not.toMatch(/[{}"]/);
  });
  it('translates system values only, keeps user-entered text as typed', () => {
    expect(describeChanges(t, { name: 'all' })).toBe('name: all');
    expect(describeChanges(t, { scopes: ['all'] })).toBe('Ruxsatlar: hammasi');
    expect(describeChanges(t, { permissions: { 'deals.read': 'own' } })).toContain("o'ziniki");
  });
  it('shows false explicitly', () => {
    expect(describeChanges(t, { enabled: false })).toBe("Yoqilgan: yo'q");
  });
  it('fieldLabel humanizes unknown keys', () => {
    expect(fieldLabel(t, 'pipelineId')).toBe('pipeline');
  });
  it('UAT X15: no raw codes — triggers, statuses, permission codes, technical ids, ISO timestamps', () => {
    expect(describeChanges(t, { name: 'UAT qoida', trigger: 'deal.won' })).toBe('name: UAT qoida · Hodisa: bitim yutilganda');
    expect(describeChanges(t, { status: 'Approved' })).toBe('Holat: tasdiqlandi');
    expect(describeChanges(t, { permissions: { 'customers.read': 'own' } })).toBe("Ruxsatlar: mijozlar — ko'rish: o'ziniki");
    expect(describeChanges(t, { scopes: ['customers.read'], keyId: '4g6ppe56c5jr' })).toBe("Ruxsatlar: mijozlar — ko'rish");
    expect(describeChanges(t, { EntityId: 'x', ExternalId: null, secretsChanged: [] })).toBe('');
    expect(describeChanges(t, { config: ['autoLead'] })).toBe("Sozlamalar: qo'ng'iroqdan lid");
    const d = describeChanges(t, { effectiveFrom: '2026-12-27T00:10:48.0076945+00:00' });
    expect(d).toMatch(/^Amal qilish boshlanishi: \d{2}\.\d{2}\.2026, \d{2}:\d{2}$/);
  });
});

describe('csvValue', () => {
  const d2: Record<string, string> = { 'fn.st.Paid': "To'langan", 'fn.st.Unpaid': "To'lanmagan", 'fn.st.Overdue': "Muddati o'tgan", 'cs.Active': 'Faol', 'chg.v.won': 'yutildi', 'chg.v.included': 'narx ichida' };
  const tt = (k: string) => d2[k] ?? k;
  it('translates statuses per entity and formats dates', () => {
    const inv = csvValue(tt, 'invoices');
    expect(inv('status', 'Paid')).toBe("To'langan");
    expect(inv('status', 'Unpaid')).toBe("To'lanmagan");
    expect(inv('dueDate', '2027-01-15')).toBe('15.01.2027');
    expect(inv('createdAt', '2027-01-15T09:05:00')).toBe('15.01.2027, 09:05');
    expect(inv('vatMode', 'included')).toBe('narx ichida');
    expect(inv('amount', 1500)).toBe(1500);
    expect(inv('customerName', 'Alfa')).toBe('Alfa');
    expect(csvValue(tt, 'employees')('status', 'Active')).toBe('Faol');
    expect(csvValue(tt, 'deals')('outcome', 'won')).toBe('yutildi');
  });
});

describe('changeValue / statusLabel', () => {
  const d3: Record<string, string> = { 'cs.Active': 'Faol', 'cs.Inactive': 'Nofaol', 'tk.st.DONE': 'Bajarildi', 'tk.pr.HIGH': 'Yuqori', 'wh.in': 'Mavjud', 'ls.Converted': 'Aylantirildi' };
  const t3 = (k: string) => d3[k] ?? k;
  it('uses each section\'s own status translation', () => {
    expect(changeValue(t3, 'Active', 'status')).toBe('Faol');
    expect(changeValue(t3, 'Inactive', 'status')).toBe('Nofaol');
    expect(changeValue(t3, 'DONE', 'status')).toBe('Bajarildi');
    expect(changeValue(t3, 'Converted', 'status')).toBe('Aylantirildi');
    expect(changeValue(t3, 'HIGH', 'priority')).toBe('Yuqori');
    expect(statusLabel(t3, 'In Stock')).toBe('Mavjud');
    expect(csvValue(t3, 'products')('status', 'In Stock')).toBe('Mavjud');
    expect(statusLabel(t3, 'Custom')).toBe('Custom');
  });
});
