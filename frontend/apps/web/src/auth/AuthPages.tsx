import { useState, type FormEvent } from 'react';
import { Link, Navigate, useNavigate } from 'react-router-dom';
import { api, ApiError } from '../api/client';
import type { UserProfile } from '../api/types';
import { useAuth } from './AuthContext';
import { Field } from '../ui/Feedback';

export function LoginPage() {
  const { user, acceptLogin } = useAuth();
  const navigate = useNavigate();
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  if (user) return <Navigate to="/" replace />;

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setError('');
    setBusy(true);
    try {
      const profile = await api.post<UserProfile>('/api/auth/login', { email, password });
      acceptLogin(profile);
      navigate('/', { replace: true });
    } catch (reason) {
      setError(reason instanceof ApiError && reason.status === 401 ? 'Email or password is incorrect.' : reason instanceof Error ? reason.message : 'Unable to sign in.');
    } finally { setBusy(false); }
  }

  return <AuthFrame title="Welcome back" subtitle="Sign in to pick up where your team left off.">
    <form className="form-stack" onSubmit={submit}>
      {error && <div className="inline-error" role="alert">{error}</div>}
      <Field label="Work email"><input autoComplete="email" type="email" value={email} onChange={event => setEmail(event.target.value)} required /></Field>
      <Field label="Password"><input autoComplete="current-password" type="password" value={password} onChange={event => setPassword(event.target.value)} required /></Field>
      <button className="button button--primary button--wide" disabled={busy}>{busy ? 'Signing in…' : 'Sign in'}<span aria-hidden="true">→</span></button>
    </form>
    <p className="auth-switch">New to WorkHub? <Link to="/register">Create an account</Link></p>
  </AuthFrame>;
}

export function RegisterPage() {
  const { user } = useAuth();
  const navigate = useNavigate();
  const [displayName, setDisplayName] = useState('');
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState('');
  const [success, setSuccess] = useState(false);
  const [busy, setBusy] = useState(false);
  if (user) return <Navigate to="/" replace />;

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setError('');
    setBusy(true);
    try {
      await api.post<UserProfile>('/api/auth/register', { displayName, email, password });
      setSuccess(true);
      window.setTimeout(() => navigate('/login', { replace: true, state: { registered: true, email } }), 1000);
    } catch (reason) { setError(reason instanceof Error ? reason.message : 'Unable to create your account.'); }
    finally { setBusy(false); }
  }

  return <AuthFrame title="Create your account" subtitle="Start with a clear place for your team's work.">
    {success ? <div className="success-panel"><span>✓</span><div><strong>Account created</strong><p>Taking you to sign in…</p></div></div> : <form className="form-stack" onSubmit={submit}>
      {error && <div className="inline-error" role="alert">{error}</div>}
      <Field label="Your name"><input autoComplete="name" value={displayName} onChange={event => setDisplayName(event.target.value)} maxLength={100} required /></Field>
      <Field label="Work email"><input autoComplete="email" type="email" value={email} onChange={event => setEmail(event.target.value)} required /></Field>
      <Field label="Password" hint="Use at least 12 characters with upper, lower, number and symbol."><input autoComplete="new-password" type="password" value={password} onChange={event => setPassword(event.target.value)} minLength={12} required /></Field>
      <button className="button button--primary button--wide" disabled={busy}>{busy ? 'Creating account…' : 'Create account'}<span aria-hidden="true">→</span></button>
    </form>}
    <p className="auth-switch">Already have an account? <Link to="/login">Sign in</Link></p>
  </AuthFrame>;
}

function AuthFrame({ title, subtitle, children }: { title: string; subtitle: string; children: React.ReactNode }) {
  return <main className="auth-screen">
    <section className="auth-aside">
      <Link to="/login" className="brand brand--light"><span className="brand-mark">w</span><span>workhub</span></Link>
      <div className="auth-aside__copy"><p className="eyebrow eyebrow--light">MAKE ROOM FOR GOOD WORK</p><h1>One calm place<br />to move work forward.</h1><p>Bring your team, projects and next steps together.</p></div>
      <div className="auth-aside__foot"><span className="avatar avatar--small">W</span><span>Built for the way teams work.</span></div>
    </section>
    <section className="auth-main"><div className="auth-card"><div className="auth-card__mark">w</div><h2>{title}</h2><p className="auth-card__subtitle">{subtitle}</p>{children}<p className="auth-legal">By continuing, you agree to keep your workspace secure and respectful.</p></div></section>
  </main>;
}
