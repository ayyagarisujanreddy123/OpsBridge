import { useCallback, useEffect, useState } from 'react';
import type { FormEvent } from 'react';

const API = import.meta.env.VITE_API_URL || 'http://localhost:5000';

type Status = 'new' | 'in_progress' | 'blocked' | 'completed' | 'cancelled';
type Priority = 'low' | 'normal' | 'high' | 'urgent';
type WorkItem = {
  id: string; title: string; sourceSystem: string; externalId: string;
  description: string | null; priority: Priority; assignedTo: string | null;
  category: string; status: Status; createdAt: string; updatedAt: string;
};
type Event = {
  id: number; itemId: string; itemTitle: string | null; eventType: string;
  oldValue: string | null; newValue: string | null; reason: string | null; occurredAt: string;
};
type Metrics = {
  total: number; byStatus: Record<string, number>;
  byPriority: Record<string, number>; unassigned: number; activityLast24Hours: number;
};

const transitions: Record<Status, Status[]> = {
  new: ['in_progress', 'cancelled'], in_progress: ['blocked', 'completed', 'cancelled'],
  blocked: ['in_progress', 'cancelled'], completed: [], cancelled: [],
};
const labels: Record<Status, string> = {
  new: 'New', in_progress: 'In progress', blocked: 'Blocked',
  completed: 'Completed', cancelled: 'Cancelled',
};

async function api<T>(path: string, init?: RequestInit): Promise<T> {
  const res = await fetch(`${API}${path}`, {
    ...init,
    headers: { 'Content-Type': 'application/json', ...(init?.headers || {}) },
  });
  if (!res.ok) {
    const text = await res.text();
    let message = `Request failed (${res.status})`;
    try {
      const body = JSON.parse(text);
      message = body.error || body.title || message;
    } catch { /* non-JSON server errors */ }
    throw new Error(message);
  }
  return res.json() as Promise<T>;
}
function stamp(iso: string): string {
  return new Date(iso).toLocaleString(undefined, {
    month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit',
  });
}

const emptyMetrics: Metrics = { total: 0, byStatus: {}, byPriority: {}, unassigned: 0, activityLast24Hours: 0 };

export default function App() {
  const [items, setItems] = useState<WorkItem[]>([]);
  const [metrics, setMetrics] = useState<Metrics>(emptyMetrics);
  const [activity, setActivity] = useState<Event[]>([]);
  const [history, setHistory] = useState<Event[]>([]);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [query, setQuery] = useState('');
  const [filter, setFilter] = useState('all');
  const [showCreate, setShowCreate] = useState(false);
  const [title, setTitle] = useState('');
  const [externalId, setExternalId] = useState('');
  const [description, setDescription] = useState('');
  const [priority, setPriority] = useState<Priority>('normal');
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);

  const refresh = useCallback(async (silent = false) => {
    try {
      const [nextItems, nextMetrics, nextEvents] = await Promise.all([
        api<WorkItem[]>('/api/items'), api<Metrics>('/api/metrics'), api<Event[]>('/api/audit'),
      ]);
      setItems(nextItems); setMetrics(nextMetrics); setActivity(nextEvents);
      setError('');
    } catch (e) {
      if (!silent) setError(e instanceof Error ? e.message : 'Unable to connect to the API.');
    } finally { setLoading(false); }
  }, []);

  useEffect(() => {
    void refresh();
    const handle = setInterval(() => void refresh(true), 15000);
    return () => clearInterval(handle);
  }, [refresh]);

  useEffect(() => {
    if (!selectedId) { setHistory([]); return; }
    void api<Event[]>(`/api/items/${selectedId}/history`).then(setHistory).catch(() => setHistory([]));
  }, [selectedId, items]);

  const selected = items.find(item => item.id === selectedId) || null;
  const visible = items.filter(item => {
    const matchesStatus = filter === 'all' || item.status === filter;
    const haystack = `${item.title} ${item.externalId} ${item.sourceSystem} ${item.assignedTo || ''}`.toLowerCase();
    return matchesStatus && haystack.includes(query.toLowerCase());
  });

  async function apply(action: () => Promise<unknown>, success: string) {
    setBusy(true); setError(''); setNotice('');
    try { await action(); setNotice(success); await refresh(); }
    catch (e) { setError(e instanceof Error ? e.message : 'Could not save change.'); }
    finally { setBusy(false); }
  }

  async function create(e: FormEvent) {
    e.preventDefault();
    await apply(async () => {
      const result = await api<{ created: boolean }>('/api/items', {
        method: 'POST', body: JSON.stringify({
          title, sourceSystem: 'dashboard', externalId, description, priority, category: 'manual',
        }),
      });
      if (!result.created) throw new Error('An item with this external ID already exists.');
      setTitle(''); setExternalId(''); setDescription(''); setShowCreate(false);
    }, 'Work item created and added to the audit trail.');
  }

  async function changeStatus(item: WorkItem, status: Status) {
    await apply(() => api(`/api/items/${item.id}/status`, {
      method: 'PATCH', body: JSON.stringify({ status, reason: 'Updated from dashboard' }),
    }), `${item.title} moved to ${labels[status].toLowerCase()}.`);
  }

  async function assign(item: WorkItem, assignee: string) {
    await apply(() => api(`/api/items/${item.id}/assign`, {
      method: 'PATCH', body: JSON.stringify({ assignedTo: assignee }),
    }), 'Assignment saved to the audit trail.');
  }

  return (
    <div className="app-shell">
      <aside className="sidebar">
        <div className="brand"><div className="brand-mark">O</div><div><strong>OpsBridge</strong><small>Integration console</small></div></div>
        <div className="nav-title">WORKSPACE</div>
        <div className="nav-item active"><span>▦</span> Operations queue</div>
        <div className="nav-item"><span>◎</span> System activity</div>
        <div className="sidebar-bottom">
          <div className="status-bubble"><span className="live-dot" /> Local demo environment</div>
          <p>Built with ASP.NET Core, SQLite, React &amp; Python. Sample data only.</p>
        </div>
      </aside>
      <main className="main-content">
        <header className="topbar">
          <div><div className="breadcrumb">Operations / Overview</div><h1>Work item command center</h1><p>One place to track requests flowing in from different systems.</p></div>
          <button className="btn btn-outline" onClick={() => void refresh()} disabled={busy}>↻ Refresh</button>
        </header>
        {error && <div className="alert alert-error" role="alert">{error}<button aria-label="Dismiss error" onClick={() => setError('')}>×</button></div>}
        {notice && <div className="alert alert-ok" role="status">{notice}<button aria-label="Dismiss message" onClick={() => setNotice('')}>×</button></div>}
        <div className="metric-grid">
          <article className="metric"><span>Total requests</span><strong>{metrics.total}</strong><small>Across connected sources</small></article>
          <article className="metric"><span>Needs triage</span><strong>{metrics.byStatus.new || 0}</strong><small>Waiting to be started</small></article>
          <article className="metric"><span>In progress</span><strong>{metrics.byStatus.in_progress || 0}</strong><small>Currently being worked</small></article>
          <article className="metric"><span>Unassigned</span><strong>{metrics.unassigned}</strong><small>Needs an owner</small></article>
        </div>
        <section className="content-card">
          <div className="section-header">
            <div><h2>Operations queue</h2><p>Review, assign, and resolve items with a complete audit history.</p></div>
            <button className="btn btn-primary" onClick={() => setShowCreate(x => !x)}>{showCreate ? 'Close form' : '+ New work item'}</button>
          </div>
          {showCreate && <form className="create-form" onSubmit={e => void create(e)}>
            <div className="form-grid">
              <label>Title<input value={title} onChange={e => setTitle(e.target.value)} required maxLength={180} placeholder="Investigate invoice mismatch" /></label>
              <label>External ID<input value={externalId} onChange={e => setExternalId(e.target.value)} required maxLength={100} placeholder="INV-2048" /></label>
              <label>Priority<select value={priority} onChange={e => setPriority(e.target.value as Priority)}><option value="low">Low</option><option value="normal">Normal</option><option value="high">High</option><option value="urgent">Urgent</option></select></label>
              <label className="wide">Description<textarea value={description} onChange={e => setDescription(e.target.value)} maxLength={2000} placeholder="Add the context needed to handle the request" /></label>
            </div><div className="form-actions"><button className="btn btn-primary" type="submit" disabled={busy}>Create request</button><span>Manual entries are saved under source “dashboard”.</span></div>
          </form>}
          <div className="toolbar"><label className="search-wrap"><span>⌕</span><input aria-label="Search work items" placeholder="Search by title, source or ID" value={query} onChange={e => setQuery(e.target.value)} /></label>
            <select aria-label="Filter status" value={filter} onChange={e => setFilter(e.target.value)}><option value="all">All statuses</option>{Object.entries(labels).map(([k,v])=><option value={k} key={k}>{v}</option>)}</select>
            <span className="results-count">{visible.length} shown</span>
          </div>
          <div className="table-wrap"><table><thead><tr><th>REQUEST</th><th>SOURCE</th><th>PRIORITY</th><th>STATUS</th><th>ASSIGNEE</th><th>UPDATED</th></tr></thead><tbody>
            {visible.map(item => <tr key={item.id} className={selectedId===item.id?'selected':''} onClick={() => setSelectedId(item.id)}>
              <td><strong>{item.title}</strong><small>{item.externalId}</small></td>
              <td>{item.sourceSystem}</td>
              <td><span className={`priority priority-${item.priority}`}>{item.priority}</span></td>
              <td><span className={`status status-${item.status}`}>{labels[item.status]}</span></td>
              <td>{item.assignedTo || <span className="muted">Unassigned</span>}</td>
              <td className="muted">{stamp(item.updatedAt)}</td>
            </tr>)}
          </tbody></table>
          {loading && <p className="empty">Loading work items…</p>}
          {!loading && visible.length === 0 && <div className="empty"><strong>No matching requests</strong><p>Use “New work item” or import sample source records with the Python connector.</p></div>}</div>
        </section>
        <section className="bottom-grid">
          <article className="content-card activity"><div className="section-header"><div><h2>Recent activity</h2><p>Every change is recorded for review.</p></div><span className="minor-chip">Audit log</span></div>
            {activity.length === 0 ? <p className="muted">Actions will appear here once you add an item.</p> : <ul className="activity-list">{activity.slice(0,5).map(event => <li key={event.id}><span className="event-dot"/><div><strong>{event.itemTitle}</strong><p>{event.eventType.replace('_',' ')} {event.newValue ? `→ ${event.newValue}` : ''}</p></div><time>{stamp(event.occurredAt)}</time></li>)}</ul>}
          </article>
          <article className="content-card integration"><h2>Integration health</h2><p>Records can be imported from a CRM or billing system with a Python connector.</p><div className="integration-row"><span>▣</span><div><strong>Idempotent imports</strong><small>Duplicate source IDs do not create duplicate cases</small></div></div><div className="integration-row"><span>◇</span><div><strong>Daily reconciliation</strong><small>Checks missing records, invalid states and identities</small></div></div><div className="integration-foot">{metrics.activityLast24Hours} audited change(s) in the last 24 hours</div></article>
        </section>
      </main>
      {selected && <div className="drawer-backdrop" onClick={() => setSelectedId(null)}>
        <aside className="drawer" onClick={e => e.stopPropagation()} aria-label="Work item details">
          <div className="drawer-top"><span>WORK ITEM DETAILS</span><button onClick={() => setSelectedId(null)} aria-label="Close details">×</button></div>
          <h2>{selected.title}</h2><p className="drawer-description">{selected.description || 'No additional description provided.'}</p>
          <div className="detail-grid"><div><span>Source</span><strong>{selected.sourceSystem}</strong></div><div><span>External ID</span><strong>{selected.externalId}</strong></div><div><span>Priority</span><strong className="capitalize">{selected.priority}</strong></div><div><span>Status</span><strong>{labels[selected.status]}</strong></div></div>
          <label className="drawer-label">Assigned to<input key={selected.id + selected.assignedTo} id="assignee-input" defaultValue={selected.assignedTo || ''} maxLength={80} placeholder="Name of owner" /></label>
          <button className="btn btn-outline block" disabled={busy} onClick={() => { const input=document.getElementById('assignee-input') as HTMLInputElement; void assign(selected, input.value); }}>Save assignment</button>
          <h3>Move to next status</h3><div className="action-row">{transitions[selected.status].length ? transitions[selected.status].map(s=><button key={s} className="btn btn-outline" disabled={busy} onClick={() => void changeStatus(selected,s)}>{labels[s]}</button>) : <p className="muted">This item has reached a final state.</p>}</div>
          <h3>Audit history</h3><div className="history-list">{history.map(event=><div className="history-entry" key={event.id}><span className="history-tick"/><div><strong>{event.eventType.replace('_',' ')}</strong><p>{event.oldValue ? `${event.oldValue} → ` : ''}{event.newValue || 'unassigned'}</p><small>{stamp(event.occurredAt)}{event.reason ? ` · ${event.reason}` : ''}</small></div></div>)}</div>
        </aside>
      </div>}
    </div>
  );
}
