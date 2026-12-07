import { useEffect, useState } from 'react';
import { Link, NavLink, useLocation, useNavigate } from 'react-router-dom';
import { api } from '../api/client';
import type { Organization } from '../api/types';
import { useAuth } from '../auth/AuthContext';
import { useToast } from '../ui/ToastContext';
import { ErrorState, LoadingState } from '../ui/Feedback';

export function WorkspaceLayout({ children }: { children: React.ReactNode }) {
  const { user, logout } = useAuth();
  const { show } = useToast();
  const navigate = useNavigate();
  const location = useLocation();
  const [organizations, setOrganizations] = useState<Organization[] | null>(null);
  const [error, setError] = useState('');

  async function loadOrganizations() {
    setError('');
    try { setOrganizations(await api.get<Organization[]>('/api/organizations')); }
    catch (reason) { setError(reason instanceof Error ? reason.message : 'Could not load organizations.'); }
  }
  useEffect(() => { void loadOrganizations(); }, [location.pathname]);

  async function signOut() {
    try { await logout(); navigate('/login', { replace: true }); }
    catch (reason) { show(reason instanceof Error ? reason.message : 'Could not sign out.', 'error'); }
  }

  return <div className="workspace-shell">
    <aside className="sidebar">
      <Link to="/" className="brand"><span className="brand-mark">w</span><span>workhub</span><span className="brand-beta">workspace</span></Link>
      <div className="sidebar__section-label">WORKSPACE</div>
      <nav className="side-nav" aria-label="Main navigation">
        <NavLink to="/" end className={({ isActive }) => `nav-link${isActive ? ' is-active' : ''}`}><span className="nav-icon">▦</span>Overview</NavLink>
      </nav>
      <div className="sidebar__section-head"><span className="sidebar__section-label">ORGANIZATIONS</span><span className="count-pill">{organizations?.length ?? '—'}</span></div>
      <nav className="side-nav side-nav--organizations" aria-label="Organizations">
        {organizations === null && !error && <LoadingState label="Loading…" />}
        {error && <ErrorState message={error} onRetry={() => void loadOrganizations()} />}
        {organizations?.map((organization, index) => <NavLink key={organization.organizationId} to={`/organizations/${organization.organizationId}`} className={({ isActive }) => `nav-link${isActive ? ' is-active' : ''}`}>
          <span className={`org-avatar org-avatar--${index % 4}`}>{organization.name.slice(0, 1).toUpperCase()}</span><span className="nav-link__text">{organization.name}</span>
        </NavLink>)}
        {organizations?.length === 0 && <div className="sidebar-empty">No organizations yet</div>}
      </nav>
      <div className="sidebar__bottom"><div className="plan-card"><span className="plan-card__spark">✳</span><strong>Keep your team in sync</strong><p>Projects, tasks and people in one place.</p><Link to="/">Explore overview <span>→</span></Link></div></div>
      <div className="sidebar__user"><span className="avatar">{user?.displayName.slice(0, 1).toUpperCase()}</span><span className="sidebar__user-copy"><strong>{user?.displayName}</strong><small>{user?.email}</small></span><button className="icon-button sidebar__logout" aria-label="Sign out" title="Sign out" onClick={() => void signOut()}>↗</button></div>
    </aside>
    <div className="workspace-main"><header className="topbar"><div className="breadcrumbs"><span>Workspace</span><span className="crumb-sep">/</span><strong>{location.pathname === '/' ? 'Overview' : (organizations?.find(org => location.pathname.includes(org.organizationId))?.name ?? 'Projects')}</strong></div><div className="topbar__actions"><span className="status-dot" />All systems operational<button className="topbar-avatar" aria-label="Account">{user?.displayName.slice(0, 1).toUpperCase()}</button></div></header>
      <main className="page-content">{children}</main>
      <footer className="app-footer"><span>© 2026 WorkHub</span><span>Thoughtful work, together.</span></footer>
    </div>
  </div>;
}
