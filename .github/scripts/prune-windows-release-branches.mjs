import { execFileSync } from "node:child_process";

const repository = "Howltan-Neo/Codex-Skin-Studio";
const publishBranch = "codex/windows-studio-publish";
const validationBranch = "codex/windows-studio-validation";
const shaPattern = /^[a-f0-9]{40}$/;
const runPattern = /^[1-9][0-9]*$/;
const tagPattern = /^v[0-9]+\.[0-9]+\.[0-9]+$/;
const publishRun = process.env.PUBLISH_RUN;

function requireCondition(condition, message) {
  if (!condition) throw new Error(message);
}

function github(path) {
  return JSON.parse(execFileSync("gh", ["api", path], { encoding: "utf8" }));
}

function run(id, branch) {
  const result = github(`repos/${repository}/actions/runs/${id}`);
  requireCondition(result.id === Number(id) && result.repository.full_name === repository &&
    result.head_repository?.full_name === repository && result.head_branch === branch &&
    result.event === "push" && result.status === "completed" && result.conclusion === "success" &&
    shaPattern.test(result.head_sha), `No successful run for the expected temporary branch ${branch}`);
  return result;
}

function readQuotedSetting(workflow, name, pattern) {
  const entries = [...workflow.matchAll(new RegExp(`^ {6}${name}: *['"]?([^'"\\s]+)['"]?\\s*$`, "gm"))];
  requireCondition(entries.length === 1 && pattern.test(entries[0][1]), `Missing or invalid publisher setting ${name}`);
  return entries[0][1];
}

requireCondition(runPattern.test(publishRun), "Provide the numeric publishing run ID");
const publication = run(publishRun, publishBranch);
requireCondition(/^\.github\/workflows\/publish-windows(?:-[0-9]+)?\.yml$/.test(publication.path),
  "This run is outside the Windows publishing workflow");
const { jobs: publishJobs } = github(`repos/${repository}/actions/runs/${publishRun}/jobs`);
requireCondition(publishJobs.some(job => job.conclusion === "success" &&
  job.steps?.some(step => step.name === "Verify, upload, and publish" && step.conclusion === "success")),
  "The publishing and anonymous download check did not finish");
const workflowFile = github(`repos/${repository}/contents/${publication.path}?ref=${publication.head_sha}`);
requireCondition(workflowFile.encoding === "base64", "Cannot read the publisher's pinned inputs");
const workflow = Buffer.from(workflowFile.content, "base64").toString("utf8");
const source = readQuotedSetting(workflow, "SOURCE_SHA", shaPattern);
const tag = readQuotedSetting(workflow, "TAG", tagPattern);
const validationId = readQuotedSetting(workflow, "VERIFIED_RUN", runPattern);
const validationSha = readQuotedSetting(workflow, "VALIDATION_SHA", shaPattern);

const validation = run(validationId, validationBranch);
requireCondition(validation.head_sha === validationSha && validation.path === ".github/workflows/candidate-lifecycle.yml",
  "The tested installer does not belong to the pinned validation branch revision");
const { jobs } = github(`repos/${repository}/actions/runs/${validationId}/jobs`);
for (const name of ["package", "install (fresh)", "install (upgrade)"]) {
  requireCondition(jobs.some(job => job.name === name && job.conclusion === "success"), `Missing successful job: ${name}`);
}
const tagRef = github(`repos/${repository}/git/ref/tags/${tag}`);
const tagSource = tagRef.object.type === "tag"
  ? github(`repos/${repository}/git/tags/${tagRef.object.sha}`).object.sha
  : tagRef.object.sha;
const comparison = github(`repos/${repository}/compare/${source}...main`);
requireCondition(tagSource === source && ["ahead", "identical"].includes(comparison.status),
  "The release source is not on main at the expected tag");
const release = github(`repos/${repository}/releases/tags/${tag}`);
const setup = release.assets.find(asset => asset.name === `CodexSkinStudio-Setup-${tag}.exe`);
const checksum = release.assets.find(asset => asset.name === "SHA256SUMS.txt");
requireCondition(release.tag_name === tag && release.published_at && !release.draft && !release.prerelease &&
  setup?.size > 0 && /^sha256:[a-f0-9]{64}$/.test(setup.digest) &&
  checksum?.size > 0 && /^sha256:[a-f0-9]{64}$/.test(checksum.digest),
  "The Windows release and its checksum must already be public");

const references = new Map([[publishBranch, publication.head_sha], [validationBranch, validationSha]]);
const refs = execFileSync("git", ["ls-remote", "--heads", "origin",
  ...[...references.keys()].map(branch => `refs/heads/${branch}`)], { encoding: "utf8" }).trim();
if (!refs) {
  console.log(`No temporary branches remain for ${tag}.`);
  process.exit(0);
}
const toDelete = [];
for (const row of refs.split("\n")) {
  const [head, ref] = row.split(/\s+/);
  const branch = ref.replace(/^refs\/heads\//, "");
  requireCondition(references.get(branch) === head, `Preserved ${branch}: it has advanced since the release`);
  for (const query of [`head=${encodeURIComponent(`Howltan-Neo:${branch}`)}`, `base=${encodeURIComponent(branch)}`]) {
    requireCondition(github(`repos/${repository}/pulls?state=open&per_page=1&${query}`).length === 0,
      `Preserved ${branch}: it is used by an open pull request`);
  }
  toDelete.push({ head, ref });
}

// A deletion lease checks the exact ref before removing it. An updated branch
// rejects the entire push, including a branch changed after the checks above.
execFileSync("git", ["push", "--atomic", ...toDelete.map(({ head, ref }) => `--force-with-lease=${ref}:${head}`),
  "origin", ...toDelete.map(({ ref }) => `:${ref}`)], { stdio: "inherit" });
console.log(`Removed ${toDelete.length} temporary branches for ${tag}.`);
