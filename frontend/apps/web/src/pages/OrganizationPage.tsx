import { useEffect, useState, type FormEvent } from 'react';
import { Link, useParams } from 'react-router-dom';
import { api } from '../api/client';
import type { Organization, Project } from '../api/types';
import { useToast } from '../ui/ToastContext';
import { EmptyState, ErrorState, Field, LoadingState, Modal, PageHeading } from '../ui/Feedback';

export function OrganizationPage() {
  const { organizationId = '' } = useParams();
  const [organization, setOrganization] = useState<Organization | null>(null);
  const [projects, setProjects] = useState<Project[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');
  const [createOpen, setCreateOpen] = useState(false);
  const [busy, setBusy] = useState(false);
  const [name, setName] = useState('');
  const [description, setDescription] = useState('');
  const [formError, setFormError] = useState('');
  const { show } = useToast();

  async function load() {
    setLoading(true); setError('');
    try {
      const [org, items] = await Promise.all([
        api.get<Organization>(`/api/organizations/${organizationId}`),
        api.get<Project[]>(`/api/organizations/${organizationId}/projects`),
      ]);
      setOrganization(org); setProjects(items);
    } catch (reason) { setError(reason instanceof Error ? reason.message : 'Could not load this organization.'); }
    finally { setLoading(false); }
  }
  useEffect(() => { void load(); }, [organizationId]);

  async function createProject(event: FormEvent<HTMLFormElement>) {
    event.preventDefault(); setBusy(true); setFormError('');
    try {
      await api.post<Project>(`/api/organizations/${organizationId}/projects`, { name, description: description || undefined });
      setCreateOpen(false); setName(''); setDescription(''); show('Project created.'); await load();
    } catch (reason) { setFormError(reason instanceof Error ? reason.message : 'Could not create project.'); }
    finally { setBusy(false); }
  }

  const canCreate = organization?.role === 'Owner' || organization?.role === 'Admin';
  if (loading) return <LoadingState />;
  if (error || !organization) return <ErrorState message={error || 'Organization not found.'} onRetry={() => void load()} />;
  return <>
    <PageHeading eyebrow={`${organization.role.toUpperCase()} · ORGANIZATION`} title={organization.name} description="A shared home for your team's projects and plans."
      action={canCreate ? <button className="button button--primary" onClick={() => setCreateOpen(true)}><span className="button-plus">+</span> New project</button> : undefined} />
    <section className="org-overview-card"><div className="org-overview-card__mark">{organization.name.slice(0, 1).toUpperCase()}</div><div><span className="eyebrow">ORGANIZATION SPACE</span><h2>{organization.name}</h2><p>Created {formatDate(organization.createdAtUtc)} · You are an {organization.role.toLowerCase()}</p></div><div className="org-overview-card__meta"><strong>{projects.length}</strong><span>projects</span></div></section>
    <section className="content-section"><div className="section-heading"><div><p className="eyebrow">PLAN, BUILD, SHIP</p><h2>Projects <span className="count-pill">{projects.length}</span></h2></div></div>
      {projects.length === 0 ? <div className="panel"><EmptyState icon="◈" title="A fresh page" description={canCreate ? 'Create a project to give your team a clear place to plan and deliver.' : 'There are no projects in this organization yet.'} action={canCreate ? <button className="button button--primary" onClick={() => setCreateOpen(true)}>Create first project</button> : undefined} /></div> : <div className="project-grid project-grid--large">{projects.map((project, index) => <Link to={`/organizations/${organizationId}/projects/${project.projectId}`} key={project.projectId} className="project-card project-card--large"><div className="project-card__top"><span className={`project-icon project-icon--${index % 4}`}>◈</span><span className={`status-label status-label--${project.status.toLowerCase()}`}>{project.status}</span></div><h3>{project.name}</h3><p>{project.description || 'A shared space for the work that matters.'}</p><div className="project-card__foot"><span>Updated {formatDate(project.updatedAtUtc)}</span><span className="row-arrow">→</span></div></Link>)}</div>}
    </section>
    {createOpen && <Modal title="Create a project" onClose={() => setCreateOpen(false)}><form className="form-stack" onSubmit={createProject}>{formError && <div className="inline-error" role="alert">{formError}</div>}<Field label="Project name"><input autoFocus value={name} onChange={event => setName(event.target.value)} maxLength={150} placeholder="e.g. Website refresh" required /></Field><Field label="Description" hint="Optional · up to 4,000 characters"><textarea value={description} onChange={event => setDescription(event.target.value)} maxLength={4000} rows={3} placeholder="What will this project move forward?" /></Field><div className="modal-actions"><button type="button" className="button button--quiet" onClick={() => setCreateOpen(false)}>Cancel</button><button className="button button--primary" disabled={busy}>{busy ? 'Creating…' : 'Create project'}</button></div></form></Modal>}
  </>;
}

export function formatDate(value: string) {
  return new Intl.DateTimeFormat(undefined, { month: 'short', day: 'numeric', year: 'numeric' }).format(new Date(value));
}
