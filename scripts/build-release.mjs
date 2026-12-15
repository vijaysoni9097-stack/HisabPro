#!/usr/bin/env node
// Build both native packages, verify a single source commit, then replace only the local latest pair.
import { spawnSync } from 'node:child_process';
import { mkdtemp, rm, open } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join, dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { randomUUID } from 'node:crypto';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const repo = 'vijaysoni9097-stack/HisabPro';
const workflow = 'desktop-builds.yml';
const artifactName = 'HisabERP-desktop-release';
const appArtifactNames = new Set([
  artifactName,
  'HisabPro-desktop-release', // Legacy complete-pair artifact name.
  'hisabpro-native-windows',
  'hisabpro-native-macos',
]);
const args = process.argv.slice(2);
if (args.includes('--help') || args.includes('-h')) {
  console.log('Usage: node scripts/build-release.mjs [--ref branch] [--run-id id] [--rebuild] [--no-clean]\nBuilds both native packages, installs the verified pair in artifacts/releases/latest, then cleans older generated files.');
  process.exit(0);
}
const sleep = ms => new Promise(r => setTimeout(r, ms));
function command(program, args, options = {}) {
  const result = spawnSync(program, args, { cwd: root, encoding: 'utf8', ...options });
  if (result.status !== 0) throw Error(`${program} failed: ${result.stderr?.trim() || result.error?.message || result.status}`);
  return result.stdout.trim();
}
function credential() {
  if (process.env.GITHUB_TOKEN || process.env.GH_TOKEN) return process.env.GITHUB_TOKEN || process.env.GH_TOKEN;
  const result = spawnSync('git', ['credential', 'fill'], {
    cwd: root, encoding: 'utf8', input: `protocol=https\nhost=github.com\npath=${repo}.git\n\n`,
    env: { ...process.env, GIT_TERMINAL_PROMPT: '0' },
  });
  const token = result.stdout?.split('\n').find(line => line.startsWith('password='))?.slice(9);
  if (result.status !== 0 || !token) throw Error('GitHub access is unavailable. Sign in to this repository using its existing GitHub account; never paste a token into source or chat.');
  return token;
}
const token = credential();
async function api(path, method = 'GET', body) {
  const response = await fetch(`https://api.github.com/repos/${repo}${path}`, {
    method, redirect: 'error', signal: AbortSignal.timeout(30000),
    headers: { Authorization: `Bearer ${token}`, Accept: 'application/vnd.github+json', 'Content-Type': 'application/json', 'X-GitHub-Api-Version': '2022-11-28' },
    ...(body ? { body: JSON.stringify(body) } : {}),
  });
  if (!response.ok) throw Error(`GitHub returned ${response.status} for ${method} ${path.split('?')[0]}.`);
  return response.status === 204 ? null : response.json();
}
async function prune() {
  const currentId = process.env.GITHUB_RUN_ID;
  if (!/^\d+$/.test(currentId || '') || process.env.GITHUB_REPOSITORY !== repo || process.env.GITHUB_REF !== 'refs/heads/main')
    throw Error('Remote cleanup runs only inside this repository’s successful main-branch release workflow.');
  const current = await api(`/actions/runs/${currentId}`);
  let currentArtifacts = [];
  for (let attempt = 0; attempt < 6; attempt++) {
    const result = await api(`/actions/runs/${currentId}/artifacts?per_page=100`);
    currentArtifacts = result.artifacts;
    if (currentArtifacts.some(a => a.name === artifactName && !a.expired)) break;
    if (attempt < 5) await sleep(2000);
  }
  if (!currentArtifacts.some(a => a.name === artifactName && !a.expired))
    throw Error('The new complete release artifact is not visible for this workflow run; older builds were left untouched.');

  const first = await api('/actions/artifacts?per_page=100');
  const all = [...first.artifacts];
  for (let page = 2; all.length < first.total_count; page++) {
    const next = await api(`/actions/artifacts?per_page=100&page=${page}`);
    if (!next.artifacts.length) break;
    all.push(...next.artifacts);
  }
  const runs = new Map([[Number(currentId), current]]); let removed = 0;
  for (const a of all) {
    if (!appArtifactNames.has(a.name)) continue;
    if (String(a.workflow_run.id) === currentId && a.name === artifactName) continue;
    if (!runs.has(a.workflow_run.id)) runs.set(a.workflow_run.id, await api(`/actions/runs/${a.workflow_run.id}`));
    const run = runs.get(a.workflow_run.id);
    if (run.workflow_id !== current.workflow_id || new Date(run.created_at) > new Date(current.created_at)) continue;
    if (String(run.id) !== currentId && run.status !== 'completed') continue;
    await api(`/actions/artifacts/${a.id}`, 'DELETE'); removed++;
  }
  console.log(`Removed ${removed} older HisabERP CI artifacts across branches; kept the new complete release. Published customer download files were not touched.`);
}
async function download(id, destination) {
  const response = await fetch(`https://api.github.com/repos/${repo}/actions/artifacts/${id}/zip`, {
    redirect: 'manual', signal: AbortSignal.timeout(30000), headers: { Authorization: `Bearer ${token}`, Accept: 'application/vnd.github+json' },
  });
  let content = response;
  if (response.status === 302) {
    const url = new URL(response.headers.get('location'));
    if (url.protocol !== 'https:') throw Error('Artifact downloads must use HTTPS.');
    // The signed storage URL gets no GitHub Authorization header.
    content = await fetch(url, { redirect: 'error', signal: AbortSignal.timeout(300000) });
  }
  if (!content.ok || !content.body) throw Error(`Artifact download returned ${content.status}.`);
  const file = await open(destination, 'wx', 0o600); let total = 0;
  try {
    for await (const chunk of content.body) {
      total += chunk.length; if (total > 1_000_000_000) throw Error('Artifact is larger than the allowed release size.');
      await file.write(chunk);
    }
  } finally { await file.close(); }
  console.log(`Downloaded ${(total / 1_000_000).toFixed(1)} MB of verified-run packages.`);
}
async function build() {
  const readArg = name => { const i = args.indexOf(name); return i < 0 ? undefined : args[i + 1]; };
  const sha = command('git', ['rev-parse', 'HEAD']);
  const ref = readArg('--ref') || command('git', ['branch', '--show-current']);
  if (!ref) throw Error('Use --ref with a pushed branch when building from a detached checkout.');
  const dirty = command('git', ['status', '--porcelain', '--untracked-files=all']).split('\n').filter(line => {
    const name = line.slice(3);
    return /^(src\/|tests\/|tools\/|scripts\/|installer\/|\.github\/|Directory\.Build\.|docs\/ROOM_AI_MODEL_LICENSE\.txt)/.test(name);
  });
  if (dirty.length) throw Error('Commit and push the current build inputs before requesting remote packages. A different or older source tree will not be substituted.');
  const branch = await api(`/branches/${encodeURIComponent(ref)}`);
  if (branch.commit.sha !== sha) throw Error('Push this source commit before building both platforms.');
  let run;
  const requestedRun = readArg('--run-id');
  if (requestedRun) {
    if (!/^\d+$/.test(requestedRun)) throw Error('Invalid workflow run ID.');
    run = await api(`/actions/runs/${requestedRun}`);
    if (run.head_sha !== sha) throw Error('The requested run is for a different source commit.');
  } else {
    const existing = await api(`/actions/workflows/${workflow}/runs?branch=${encodeURIComponent(ref)}&per_page=30`);
    run = existing.workflow_runs.find(r => r.head_sha === sha && (r.status !== 'completed' || r.conclusion === 'success'));
    if (!run || args.includes('--rebuild')) {
      const requestId = randomUUID();
      await api(`/actions/workflows/${workflow}/dispatches`, 'POST', { ref, inputs: { source_sha: sha, request_id: requestId } });
      run = undefined;
      for (let i = 0; i < 20 && !run; i++) {
        await sleep(3000);
        const runs = await api(`/actions/workflows/${workflow}/runs?branch=${encodeURIComponent(ref)}&per_page=30`);
        run = runs.workflow_runs.find(r => r.head_sha === sha && r.display_title.includes(requestId));
      }
      if (!run) throw Error('GitHub accepted the build, but its run is not visible yet. Retry this command to collect it.');
    }
  }
  if (run.path !== `.github/workflows/${workflow}`) throw Error('The selected run is not the trusted desktop package workflow.');
  console.log(`Building Windows x64 and Mac arm64 from ${sha}\n${run.html_url}`);
  const deadline = Date.now() + 45 * 60000; let last = '';
  while (true) {
    if (Date.now() > deadline) throw Error('The build is still pending. Retry the command later; previous packages are intact.');
    run = await api(`/actions/runs/${run.id}`);
    const state = `${run.status}${run.conclusion ? ': ' + run.conclusion : ''}`;
    if (state !== last) { console.log(`Native build status: ${state}`); last = state; }
    if (run.status === 'completed') break;
    await sleep(15000);
  }
  if (run.conclusion !== 'success') {
    const jobs = await api(`/actions/runs/${run.id}/jobs?per_page=100`);
    for (const job of jobs.jobs) console.log(`${job.name}: ${job.conclusion || job.status}`);
    throw Error(`Both platforms did not pass. Existing local packages were kept. See ${run.html_url}`);
  }
  const artifacts = await api(`/actions/runs/${run.id}/artifacts?per_page=100`);
  const artifact = artifacts.artifacts.find(a => a.name === artifactName && !a.expired);
  if (!artifact) throw Error('The verified complete release artifact is not available.');
  const temporary = await mkdtemp(join(tmpdir(), 'hisabpro-release-'));
  const python = process.platform === 'win32' ? 'python' : 'python3';
  try {
    const archive = join(temporary, 'paired-release.zip');
    await download(artifact.id, archive);
    console.log(command(python, ['scripts/desktop_release.py', 'install', archive, '--commit', sha]));
    if (!args.includes('--no-clean')) console.log(command(python, ['scripts/desktop_release.py', 'clean', '--apply']));
  } finally { await rm(temporary, { recursive: true, force: true }); }
  console.log('Ready: artifacts/releases/latest (Windows installer, Mac package, checksums and source manifest).');
}

try { await (args[0] === 'prune' ? prune() : build()); }
catch (error) { console.error(error.message); process.exitCode = 1; }
