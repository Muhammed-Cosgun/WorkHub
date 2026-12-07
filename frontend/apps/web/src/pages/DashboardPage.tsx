import { useEffect, useMemo, useState, type FormEvent } from 'react';
import { Link } from 'react-router-dom';
import { api } from '../api/client';
import type { Organization, Project, WorkTask } from '../api/types';
import { useToast } from '../ui/ToastContext';
import { EmptyState, ErrorState, Field, LoadingState, Modal, PageHeading } from '../ui/Feedback';

interface DashboardData { organizations: Organization[]; projects: Project[]; tasks: WorkTask[] }

export function DashboardPage() {
  const [data, setData] = useState<DashboardData | null>(null);
  const [error, setError] = useState('');
  const [createOpen, setCreateOpen] = useState(false);
  const [busy, setBusy] = useState(false);
  const [name, setName] = useState('');
  const [formError, setFormError] = useState('');
  const { show } = useToast();

  async function load() {
    setError('');
    try {
      const organizations = await api.get<Organization[]>('/api/organizations');
      const projectsByOrganization = await Promise.all(organizations.map(org => api.get<Project[]>(`/api/organizations/${org.organizationId}/projects`)));
      const projects = projectsByOrganization.flat();
      const tasksByProject = await Promise.all(projects.map(project => api.get<WorkTask[]>(`/api/organizations/${project.organizationId}/projects/${project.projectId}/tasks`)));
      setData({ organizations, projects, tasks: tasksByProject.flat() });
    } catch (reason) { setError(reason instanceof Error ? reason.message : 'Could not load your workspace.'); }
  }
  useEffect(() => { void load(); }, []);

  const counts = useMemo(() => ({
    todo: data?.tasks.filter(task => task.status === 'Todo').length ?? 0,
    progress: data?.tasks.filter(task => task.status === 'InProgress').length ?? 0,
    done: data?.tasks.filter(task => task.status === 'Done').length ?? 0,
  }), [data]);

  async function createOrganization(event: FormEvent<HTMLFormElement>) {
    event.preventDefault(); setBusy(true); setFormError('');
    try {
      await api.post<Organization>('/api/organizations', { name });
      setCreateOpen(false); setName(''); show('Organization created.'); await load();
    } catch (reason) { setFormError(reason instanceof Error ? reason.message : 'Could not create organization.'); }
    finally { setBusy(false); }
  }

  return <>
    <PageHeading eyebrow="YOUR TEAM, IN SYNC" title="Good work starts here." description="A clear view of what's moving across your teams."
      action={<button className="button button--primary" onClick={() => setCreateOpen(true)}><span className="button-plus">+</span> New organization</button>} />
    {error ? <ErrorState message={error} onRetry={() => void load()} /> : data === null ? <LoadingState /> : <>
      <section className="welcome-banner"><div className="welcome-banner__copy"><span className="welcome-banner__tag"><span className="status-dot status-dot--light" />YOUR WORKSPACE</span><h2>Make progress feel simple.</h2><p>Organize the work, keep the team moving, and know what needs attention next.</p><Link to={data.organizations[0] ? `/organizations/${data.organizations[0].organizationId}` : '#'} className="banner-link">{data.organizations[0] ? 'Open your organization' : 'Create your first organization'} <span>→</span></Link></div><div className="welcome-art" aria-hidden="true"><div className="art-orbit art-orbit--one" /><div className="art-orbit art-orbit--two" /><div className="art-core"><span>W</span></div><div className="art-chip art-chip--a">✦</div><div className="art-chip art-chip--b">✓</div><div className="art-chip art-chip--c">↗</div></div></section>
      <section className="stat-grid" aria-label="Workspace summary">
        <StatCard icon="▤" label="Organizations" value={data.organizations.length} tone="blue" note="Your team spaces" />
        <StatCard icon="◈" label="Active projects" value={data.projects.filter(project => project.status === 'Active').length} tone="purple" note={`${data.projects.length} total projects`} />
        <StatCard icon="◷" label="In progress" value={counts.progress} tone="orange" note={`${counts.todo} waiting to start`} />
        <StatCard icon="✓" label="Completed tasks" value={counts.done} tone="green" note="Across your projects" />
      </section>
      <section className="dashboard-columns">
        <div className="panel panel--organizations"><div className="panel-heading"><div><p className="eyebrow">YOUR TEAM SPACES</p><h2>Organizations</h2></div><button className="text-button" onClick={() => setCreateOpen(true)}>Add new <span>+</span></button></div>
          {data.organizations.length === 0 ? <EmptyState icon="⌂" title="Start with an organization" description="Create a team space to bring projects and tasks together." action={<button className="button button--primary" onClick={() => setCreateOpen(true)}>Create organization</button>} /> : <div className="organization-list">{data.organizations.map((organization, index) => <Link className="organization-row" to={`/organizations/${organization.organizationId}`} key={organization.organizationId}><span className={`org-avatar org-avatar--${index % 4}`}>{organization.name.slice(0, 1).toUpperCase()}</span><span className="organization-row__main"><strong>{organization.name}</strong><small>{data.projects.filter(project => project.organizationId === organization.organizationId).length} projects · {organization.role}</small></span><span className="row-arrow">→</span></Link>)}</div>}
        </div>
        <div className="panel panel--tasks"><div className="panel-heading"><div><p className="eyebrow">ACROSS YOUR WORK</p><h2>Task pulse</h2></div><span className="live-pill">LIVE</span></div>
          {data.tasks.length === 0 ? <EmptyState icon="◷" title="No tasks on the board" description="Open a project to add the first task and get momentum going." /> : <div className="task-pulse"><PulseRow label="To do" value={counts.todo} total={data.tasks.length} color="var(--amber)" /><PulseRow label="In progress" value={counts.progress} total={data.tasks.length} color="var(--blue)" /><PulseRow label="Done" value={counts.done} total={data.tasks.length} color="var(--green)" /><div className="pulse-footer"><span>{data.tasks.length} tasks in view</span><span>Across {data.projects.length} projects</span></div></div>}
        </div>
      </section>
      <section className="panel recent-projects"><div className="panel-heading"><div><p className="eyebrow">KEEP THE MOMENTUM</p><h2>Projects</h2></div></div>
        {data.projects.length === 0 ? <EmptyState icon="◈" title="Your first project is one step away" description="Choose an organization and create a project to give the work a home." /> : <div className="project-grid">{data.projects.slice(0, 6).map(project => <ProjectCard project={project} taskCount={data.tasks.filter(task => task.projectId === project.projectId).length} key={project.projectId} />)}</div>}
      </section>
    </>}
    {createOpen && <Modal title="Create an organization" onClose={() => setCreateOpen(false)}><form className="form-stack" onSubmit={createOrganization}>{formError && <div className="inline-error" role="alert">{formError}</div>}<Field label="Organization name"><input autoFocus value={name} onChange={event => setName(event.target.value)} maxLength={100} placeholder="e.g. Acme Product Team" required /></Field><div className="modal-actions"><button type="button" className="button button--quiet" onClick={() => setCreateOpen(false)}>Cancel</button><button className="button button--primary" disabled={busy}>{busy ? 'Creating…' : 'Create organization'}</button></div></form></Modal>}
  </>;
}

function StatCard({ icon, label, value, tone, note }: { icon: string; label: string; value: number; tone: string; note: string }) {
  return <div className="stat-card"><div className={`stat-card__icon stat-card__icon--${tone}`}>{icon}</div><div className="stat-card__value">{value}</div><div className="stat-card__label">{label}</div><div className="stat-card__note">{note}</div></div>;
}

function PulseRow({ label, value, total, color }: { label: string; value: number; total: number; color: string }) {
  const percentage = total === 0 ? 0 : Math.round(value / total * 100);
  return <div className="pulse-row"><div className="pulse-row__label"><span><i style={{ background: color }} />{label}</span><strong>{value}</strong></div><div className="progress-track"><span style={{ width: `${percentage}%`, background: color }} /></div></div>;
}

function ProjectCard({ project, taskCount }: { project: Project; taskCount: number }) {
  return <Link to={`/organizations/${project.organizationId}/projects/${project.projectId}`} className="project-card"><div className="project-card__top"><span className="project-icon">◈</span><span className={`status-label status-label--${project.status.toLowerCase()}`}>{project.status}</span></div><h3>{project.name}</h3><p>{project.description || 'A shared space for the work that matters.'}</p><div className="project-card__foot"><span><span className="mini-icon">◷</span>{taskCount} tasks</span><span className="row-arrow">→</span></div></Link>;
}
