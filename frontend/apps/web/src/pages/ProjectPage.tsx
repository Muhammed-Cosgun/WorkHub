import { useEffect, useState, type FormEvent } from 'react';
import { Link, useParams } from 'react-router-dom';
import { api } from '../api/client';
import type { Organization, Project, TaskPriority, WorkTask } from '../api/types';
import { useAuth } from '../auth/AuthContext';
import { useToast } from '../ui/ToastContext';
import { EmptyState, ErrorState, Field, LoadingState, Modal, PageHeading } from '../ui/Feedback';
import { formatDate } from './OrganizationPage';

const priorities: TaskPriority[] = ['Low', 'Medium', 'High', 'Urgent'];

export function ProjectPage() {
  const { organizationId = '', projectId = '' } = useParams();
  const { user } = useAuth();
  const { show } = useToast();
  const [organization, setOrganization] = useState<Organization | null>(null);
  const [project, setProject] = useState<Project | null>(null);
  const [tasks, setTasks] = useState<WorkTask[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');
  const [createOpen, setCreateOpen] = useState(false);
  const [busy, setBusy] = useState(false);
  const [formError, setFormError] = useState('');
  const [title, setTitle] = useState('');
  const [description, setDescription] = useState('');
  const [priority, setPriority] = useState<TaskPriority>('Medium');
  const [assignToMe, setAssignToMe] = useState(false);

  async function load() {
    setLoading(true); setError('');
    try {
      const [org, projectData, taskData] = await Promise.all([
        api.get<Organization>(`/api/organizations/${organizationId}`),
        api.get<Project>(`/api/organizations/${organizationId}/projects/${projectId}`),
        api.get<WorkTask[]>(`/api/organizations/${organizationId}/projects/${projectId}/tasks`),
      ]);
      setOrganization(org); setProject(projectData); setTasks(taskData);
    } catch (reason) { setError(reason instanceof Error ? reason.message : 'Could not load this project.'); }
    finally { setLoading(false); }
  }
  useEffect(() => { void load(); }, [organizationId, projectId]);

  async function createTask(event: FormEvent<HTMLFormElement>) {
    event.preventDefault(); setBusy(true); setFormError('');
    try {
      await api.post<WorkTask>(`/api/organizations/${organizationId}/projects/${projectId}/tasks`, {
        title, description: description || undefined, priority, assigneeUserId: assignToMe ? user?.userId : null,
      });
      setCreateOpen(false); setTitle(''); setDescription(''); setAssignToMe(false); show('Task added to the project.'); await load();
    } catch (reason) { setFormError(reason instanceof Error ? reason.message : 'Could not create task.'); }
    finally { setBusy(false); }
  }

  if (loading) return <LoadingState />;
  if (error || !project || !organization) return <ErrorState message={error || 'Project not found.'} onRetry={() => void load()} />;
  const openCount = tasks.filter(task => task.status !== 'Done').length;
  return <>
    <div className="back-link-wrap"><Link to={`/organizations/${organizationId}`} className="back-link">← {organization.name}</Link></div>
    <PageHeading eyebrow={`${organization.name.toUpperCase()} · PROJECT`} title={project.name} description={project.description || 'Keep the plan clear and the next step visible.'}
      action={project.status === 'Active' ? <button className="button button--primary" onClick={() => setCreateOpen(true)}><span className="button-plus">+</span> New task</button> : undefined} />
    <section className="project-summary-strip"><div className="summary-project-icon">◈</div><div className="summary-strip__title"><span className="eyebrow">PROJECT STATUS</span><strong>{project.status}</strong></div><span className="summary-divider" /><div className="summary-strip__item"><strong>{tasks.length}</strong><span>all tasks</span></div><div className="summary-strip__item"><strong>{openCount}</strong><span>open</span></div><div className="summary-strip__item"><strong>{tasks.filter(task => task.status === 'Done').length}</strong><span>completed</span></div><span className="summary-strip__updated">Updated {formatDate(project.updatedAtUtc)}</span></section>
    <section className="content-section"><div className="section-heading"><div><p className="eyebrow">THE WORK</p><h2>Tasks <span className="count-pill">{tasks.length}</span></h2></div><div className="task-legend"><span><i className="legend-dot legend-dot--todo" />To do</span><span><i className="legend-dot legend-dot--progress" />In progress</span><span><i className="legend-dot legend-dot--done" />Done</span></div></div>
      {tasks.length === 0 ? <div className="panel"><EmptyState icon="☷" title={project.status === 'Archived' ? 'This project is read-only' : 'Start with a small win'} description={project.status === 'Archived' ? 'Archived projects cannot be changed.' : 'Add the first task and make the next step clear.'} action={project.status === 'Active' ? <button className="button button--primary" onClick={() => setCreateOpen(true)}>Create first task</button> : undefined} /></div> : <div className="panel task-table-panel"><div className="task-table-head"><span>Task</span><span>Status</span><span>Priority</span><span>Assignee</span><span>Updated</span></div><div className="task-table">{tasks.map(task => <Link className="task-row" to={`/organizations/${organizationId}/projects/${projectId}/tasks/${task.taskId}`} key={task.taskId}><span className="task-row__title"><span className={`task-check task-check--${task.status.toLowerCase()}`}>{task.status === 'Done' ? '✓' : task.status === 'InProgress' ? '◐' : ''}</span><span><strong>{task.title}</strong><small>{task.description || 'No description'}</small></span></span><span><StatusPill value={task.status} /></span><span><PriorityPill value={task.priority} /></span><span className="assignee-cell">{task.assigneeUserId ? task.assigneeUserId === user?.userId ? <><span className="avatar avatar--tiny">{user.displayName.slice(0, 1).toUpperCase()}</span>You</> : <span className="user-id-short">{task.assigneeUserId.slice(0, 8)}</span> : <span className="muted">Unassigned</span>}</span><span className="task-updated">{formatDate(task.updatedAtUtc)}</span></Link>)}</div></div>}
    </section>
    {createOpen && <Modal title="Add a task" onClose={() => setCreateOpen(false)}><form className="form-stack" onSubmit={createTask}>{formError && <div className="inline-error" role="alert">{formError}</div>}<Field label="Task title"><input autoFocus value={title} onChange={event => setTitle(event.target.value)} maxLength={200} placeholder="What needs to get done?" required /></Field><Field label="Description" hint="Optional"><textarea value={description} onChange={event => setDescription(event.target.value)} maxLength={10000} rows={3} placeholder="Add a little context" /></Field><Field label="Priority"><select value={priority} onChange={event => setPriority(event.target.value as TaskPriority)}>{priorities.map(value => <option key={value}>{value}</option>)}</select></Field><label className="check-field"><input type="checkbox" checked={assignToMe} onChange={event => setAssignToMe(event.target.checked)} /><span>Assign this to me</span></label><div className="modal-actions"><button type="button" className="button button--quiet" onClick={() => setCreateOpen(false)}>Cancel</button><button className="button button--primary" disabled={busy}>{busy ? 'Adding…' : 'Add task'}</button></div></form></Modal>}
  </>;
}

export function StatusPill({ value }: { value: WorkTask['status'] }) {
  return <span className={`task-status task-status--${value.toLowerCase()}`}><i />{value === 'InProgress' ? 'In progress' : value === 'Todo' ? 'To do' : 'Done'}</span>;
}

export function PriorityPill({ value }: { value: TaskPriority }) {
  return <span className={`priority priority--${value.toLowerCase()}`}><i />{value}</span>;
}
