/**
 * Yagona real vaqt ulanishi (WebSocket, /chat/ws): chat, qo'ng'iroqlar va boshqa server hodisalari shu bitta ulanish orqali keladi.
 * Obunachi bo'lsa ulanadi, oxirgisi ketsa yopiladi. Avtomatik qayta ulanish (eksponensial kutish, maks. 30 s), 25 s da ping.
 * Server Origin va cookie sessiyani tekshiradi; token JavaScript'ga ko'rinmaydi.
 */
import { identityQuery } from './sessionIdentity';

/** data shakli hodisa turiga bog'liq — obunachi o'zi aniqlaydi. */
export interface RealtimeEvent { type: string; data?: any }
type Listener = (e: RealtimeEvent) => void;
type StateListener = (connected: boolean) => void;

class RealtimeClient {
  private ws: WebSocket | null = null;
  private org: string | null = null;
  private listeners = new Set<Listener>();
  private stateListeners = new Set<StateListener>();
  private attempt = 0;
  private timer: ReturnType<typeof setTimeout> | undefined;
  private ping: ReturnType<typeof setInterval> | undefined;
  private idle: ReturnType<typeof setTimeout> | undefined;
  connected = false;

  subscribe(org: string, l: Listener): () => void {
    if (this.org !== org) { this.close(); this.org = org; }
    clearTimeout(this.idle); this.idle = undefined;
    this.listeners.add(l);
    if (!this.ws && !this.timer) this.connect();
    return () => {
      this.listeners.delete(l);
      // Sahifa almashganda (yoki React qayta o'rnatganda) ulanish uzilib-ulanmasligi uchun biroz kutib yopiladi
      if (this.listeners.size === 0) { clearTimeout(this.idle); this.idle = setTimeout(() => { if (this.listeners.size === 0) this.close(); }, 3000); }
    };
  }

  onState(l: StateListener): () => void { this.stateListeners.add(l); return () => { this.stateListeners.delete(l); }; }

  send(msg: object) { if (this.ws?.readyState === WebSocket.OPEN) this.ws.send(JSON.stringify(msg)); }

  private setConnected(v: boolean) { this.connected = v; this.stateListeners.forEach((l) => l(v)); }

  private connect() {
    this.timer = undefined;
    const ws = new WebSocket(`${location.protocol === 'https:' ? 'wss' : 'ws'}://${location.host}/api/v1/chat/ws${identityQuery()}`);
    this.ws = ws;
    ws.onopen = () => {
      this.attempt = 0; this.setConnected(true);
      this.ping = setInterval(() => ws.readyState === WebSocket.OPEN && ws.send('{"type":"ping"}'), 25_000);
      this.listeners.forEach((l) => l({ type: 'open' })); // uzilish vaqtida o'tkazib yuborilganlarni qayta yuklash uchun
    };
    ws.onmessage = (ev) => {
      let e: RealtimeEvent; try { e = JSON.parse(ev.data); } catch { return; } // buzuq kadr e'tiborsiz
      this.listeners.forEach((l) => l(e));
    };
    ws.onclose = () => {
      clearInterval(this.ping);
      if (this.ws !== ws) return; // eski ulanish
      this.ws = null; this.setConnected(false);
      if (this.listeners.size > 0) this.timer = setTimeout(() => this.connect(), Math.min(30_000, 1000 * 2 ** this.attempt++));
    };
    ws.onerror = () => ws.close();
  }

  private close() {
    clearTimeout(this.idle); this.idle = undefined;
    clearTimeout(this.timer); this.timer = undefined; clearInterval(this.ping);
    const ws = this.ws; this.ws = null;
    if (ws) { ws.onclose = null; ws.close(); }
    if (this.connected) this.setConnected(false);
    this.attempt = 0;
  }
}

export const realtime = new RealtimeClient();
