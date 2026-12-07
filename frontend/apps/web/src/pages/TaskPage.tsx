import { useEffect, useState, type FormEvent } from 'react';
import { Link, useParams } from 'react-router-dom';
import { api, ApiError } from '../api/client';
import type { Organization, Project, TaskPriority, TaskStatus, WorkTask } from '../api/types';
import { useAuth } from '../auth/AuthContext';
import { useToast } from '../ui/ToastContext';
import { ErrorState, Field, LoadingState, PageHeading } from '../ui/Feedback';
import { formatDate } from './OrganizationPage';
import { PriorityPill, StatusPill } from './ProjectPage';

const statuses: TaskStatus[] = ['Todo', 'InProgress', 'Done'];
const priorities: TaskPriority[] = ['Low', 'Medium', 'High', 'Urgent'];

export function TaskPage() {
  const { organizationId = '', projectId = '', taskId = '' } = useParams();
  const { user } = useAuth();
  const { show } = useToast();
  const [organization, setOrganization] = useState<Organization | null>(null);
  const [project, setProject] = useState<Project | null>(null);
  const [task, setTask] = useState<WorkTask | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');
  const [saveError, setSaveError] = useState('');
  const [busy, setBusy] = useState(false);
  const [title, setTitle] = useState('');
  const [description, setDescription] = useState('');
  const [priority, setPriority] = useState<TaskPriority>('Medium');
  const [status, setStatus] = useState<TaskStatus>('Todo');
  const [assigneeUserId, setAssigneeUserId] = useState('');

  async function load() {
    setLoading(true); setError('');
    try {
      const [org, projectData, taskData] = await Promise.all([
        api.get<Organization>(`/api/organizations/${organizationId}`),
        api.get<Project>(`/api/organizations/${organizationId}/projects/${projectId}`),
        api.get<WorkTask>(`/api/organizations/${organizationId}/projects/${projectId}/tasks/${taskId}`),
      ]);
      setOrganization(org); setProject(projectData); setTask(taskData); syncForm(taskData);
    } catch (reason) { setError(reason instanceof Error ? reason.message : 'Could not load this task.'); }
    finally { setLoading(false); }
  }
  useEffect(() => { void load(); }, [organizationId, projectId, taskId]);

  function syncForm(item: WorkTask) {
    setTitle(item.title); setDescription(item.description ?? ''); setPriority(item.priority);
    setStatus(item.status); setAssigneeUserId(item.assigneeUserId ?? '');
  }

  async function saveDetails(event: FormEvent<HTMLFormElement>) {
    event.preventDefault(); if (!task) return;
    setBusy(true); setSaveError('');
    try {
      const updated = await api.put<WorkTask>(taskPath, { title, description: description || undefined, priority, version: task.version });
      setTask(updated); syncForm(updated); show('Task details saved.');
    } catch (reason) { setSaveError(friendlyError(reason)); }
    finally { setBusy(false); }
  }

  async function changeStatus(event: FormEvent<HTMLFormElement>) {
    event.preventDefault(); if (!task) return;
    setBusy(true); setSaveError('');
    try {
      const updated = await api.patch<WorkTask>(`${taskPath}/status`, { status, version: task.version });
      setTask(updated); syncForm(updated); show('Task status updated.');
    } catch (reason) { setSaveError(friendlyError(reason)); }
    finally { setBusy(false); }
  }

  async function changeAssignee(event: FormEvent<HTMLFormElement>) {
    event.preventDefault(); if (!task) return;
    await saveAssignee(assigneeUserId.trim() || null);
  }

  async function saveAssignee(value: string | null) {
    if (!task) return;
    setBusy(true); setSaveError('');
    try {
      const updated = await api.put<WorkTask>(`${taskPath}/assignee`, {
        assigneeUserId: value,
        version: task.version,
      });
      setTask(updated); syncForm(updated); show(updated.assigneeUserId ? 'Task assigned.' : 'Task unassigned.');
    } catch (reason) { setSaveError(friendlyError(reason)); }
    finally { setBusy(false); }
  }

  const taskPath = `/api/organizations/${organizationId}/projects/${projectId}/tasks/${taskId}`;
  if (loading) return <LoadingState />;
  if (error || !organization || !project || !task) return <ErrorState message={error || 'Task not found.'} onRetry={() => void load()} />;
  const readOnly = project.status === 'Archived';
  return <>
    <div className="back-link-wrap"><Link to={`/organizations/${organizationId}/projects/${projectId}`} className="back-link">← {project.name}</Link></div>
    <PageHeading eyebrow={`${organization.name.toUpperCase()} · TASK`} title={task.title} description={`Created ${formatDate(task.createdAtUtc)} · Updated ${formatDate(task.updatedAtUtc)}`} />
    <div className="task-detail-layout">
      <section className="panel task-editor-panel"><div className="panel-heading"><div><p className="eyebrow">TASK DETAILS</p><h2>Edit the work</h2></div><span className="version-pill">Version {task.version}</span></div>
        {saveError && <div className="inline-error inline-error--wide" role="alert">{saveError}</div>}
        {readOnly && <div className="notice-bar">This project is archived. Tasks are read-only.</div>}
        <form className="form-stack" onSubmit={saveDetails}>
          <Field label="Title"><input value={title} onChange={event => setTitle(event.target.value)} maxLength={200} required disabled={readOnly} /></Field>
          <Field label="Description" hint="Optional"><textarea value={description} onChange={event => setDescription(event.target.value)} maxLength={10000} rows={6} disabled={readOnly} placeholder="Add context, notes or next steps" /></Field>
          <Field label="Priority"><select value={priority} onChange={event => setPriority(event.target.value as TaskPriority)} disabled={readOnly}>{priorities.map(value => <option key={value}>{value}</option>)}</select></Field>
          {!readOnly && <div className="form-actions"><button className="button button--primary" disabled={busy}>{busy ? 'Saving…' : 'Save changes'}</button><button type="button" className="button button--quiet" onClick={() => syncForm(task)}>Discard</button></div>}
        </form>
      </section>
      <aside className="task-side-column">
        <section className="panel task-side-panel"><div className="panel-heading"><div><p className="eyebrow">PROGRESS</p><h2>Status</h2></div></div><div className="current-status"><StatusPill value={task.status} /></div>
          {!readOnly && <form className="form-stack form-stack--compact" onSubmit={changeStatus}><Field label="Move to"><select value={status} onChange={event => setStatus(event.target.value as TaskStatus)}>{statuses.map(value => <option value={value} key={value}>{value === 'Todo' ? 'To do' : value === 'InProgress' ? 'In progress' : value}</option>)}</select></Field><button className="button button--secondary button--wide" disabled={busy}>Update status</button></form>}
        </section>
        <section className="panel task-side-panel"><div className="panel-heading"><div><p className="eyebrow">OWNERSHIP</p><h2>Assignee</h2></div></div><div className="assignee-profile">{task.assigneeUserId ? <><span className="avatar">{task.assigneeUserId === user?.userId ? user.displayName.slice(0, 1).toUpperCase() : task.assigneeUserId.slice(0, 1).toUpperCase()}</span><span><strong>{task.assigneeUserId === user?.userId ? 'You' : 'Team member'}</strong><small>{task.assigneeUserId === user?.userId ? user.email : `${task.assigneeUserId.slice(0, 8)}…`}</small></span></> : <><span className="avatar avatar--empty">—</span><span><strong>Unassigned</strong><small>Ready for an owner</small></span></>}</div>
          {!readOnly && <form className="form-stack form-stack--compact" onSubmit={changeAssignee}><Field label="User ID" hint="Use your ID to assign this to yourself, or enter a teammate's ID."><input value={assigneeUserId} onChange={event => setAssigneeUserId(event.target.value)} placeholder={user?.userId} /></Field><div className="button-row"><button type="button" className="button button--quiet button--small" onClick={() => setAssigneeUserId(user?.userId ?? '')}>Assign to me</button><button className="button button--secondary button--small" disabled={busy}>Save assignee</button></div><button type="button" className="text-button text-button--danger" disabled={busy || !task.assigneeUserId} onClick={() => void saveAssignee(null)}>Unassign task</button></form>}
        </section>
        <section className="panel task-side-panel task-metadata"><p className="eyebrow">DETAILS</p><div><span>Priority</span><PriorityPill value={task.priority} /></div><div><span>Created by</span><strong>{task.createdByUserId === user?.userId ? 'You' : task.createdByUserId.slice(0, 8)}</strong></div><div><span>Task ID</span><code>{task.taskId.slice(0, 8)}…</code></div></section>
      </aside>
    </div>
  </>;
}

function friendlyError(reason: unknown) {
  if (reason instanceof ApiError && reason.status === 409) return 'This task changed in another session. Your version is out of date. Reload the task and try again.';
  if (reason instanceof ApiError && reason.status === 403) return 'Your organization access changed. Refresh the page and try again.';
  return reason instanceof Error ? reason.message : 'The task could not be saved.';
}
