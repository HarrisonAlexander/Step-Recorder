using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StepRecorder;

// Training.html: a self-contained training module built from a recording. Learn walks through the
// steps with the target control pulsing on the screenshot; Quiz asks the learner to click the right
// spot on the screen (highlight removed), pick the next step, put steps in order and explain why;
// Flashcards drill terms, reasons and decisions. Scores go to a SCORM 1.2 LMS when one is present,
// and `--scorm` packages the module for upload.
public static class TrainingWriter
{
    public static string Write(RecordingResult r, string dir, int passMark = 80)
    {
        var html = Build(r, dir, passMark, scorm: false);
        var path = Path.Combine(dir, "Training.html");
        File.WriteAllText(path, html, new UTF8Encoding(false));
        return path;
    }

    // A SCORM 1.2 package (imsmanifest.xml + index.html) ready for an LMS upload.
    public static string WriteScorm(RecordingResult r, string dir, int passMark = 80)
    {
        string title = r.Title ?? "Recorded procedure";
        string slug = SkillWriter.Slug(title);
        var zipPath = Path.Combine(dir, $"{slug}-scorm.zip");
        if (File.Exists(zipPath)) File.Delete(zipPath);
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        void Entry(string name, string text)
        {
            using var w = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
            w.Write(text);
        }
        Entry("imsmanifest.xml", Manifest(slug, title, passMark));
        Entry("index.html", Build(r, dir, passMark, scorm: true));
        return zipPath;
    }

    private static string X(string s) => WebUtility.HtmlEncode(s);

    public static string Manifest(string slug, string title, int passMark) => $"""
<?xml version="1.0" encoding="UTF-8"?>
<manifest identifier="steprec-{slug}" version="1.0"
  xmlns="http://www.imsproject.org/xsd/imscp_rootv1p1p2"
  xmlns:adlcp="http://www.adlnet.org/xsd/adlcp_rootv1p2"
  xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"
  xsi:schemaLocation="http://www.imsproject.org/xsd/imscp_rootv1p1p2 imscp_rootv1p1p2.xsd http://www.imsglobal.org/xsd/imsmd_rootv1p2p1 imsmd_rootv1p2p1.xsd http://www.adlnet.org/xsd/adlcp_rootv1p2 adlcp_rootv1p2.xsd">
  <metadata><schema>ADL SCORM</schema><schemaversion>1.2</schemaversion></metadata>
  <organizations default="org-{slug}">
    <organization identifier="org-{slug}">
      <title>{X(title)}</title>
      <item identifier="item-{slug}" identifierref="res-{slug}" isvisible="true">
        <title>{X(title)}</title>
        <adlcp:masteryscore>{passMark}</adlcp:masteryscore>
      </item>
    </organization>
  </organizations>
  <resources>
    <resource identifier="res-{slug}" type="webcontent" adlcp:scormtype="sco" href="index.html">
      <file href="index.html"/>
    </resource>
  </resources>
</manifest>
""";

    private static string Plain(string s) => Regex.Replace(Regex.Replace(s, @"\[\[(.+?)\]\]", "$1"), @"\*\*|`", "");

    // Everything the page needs, as one JSON document embedded in it.
    public static object Data(RecordingResult r, string dir, int passMark)
    {
        var ps = r.Parameters;
        var steps = new List<object>();
        int n = 0;
        foreach (var s in r.Steps.Where(s => !s.Hidden))
        {
            if (s.Action == "User Comment")
            {
                steps.Add(new { kind = "note", html = Instructions.ToHtml(s.Instruction ?? s.Comment ?? "", ps) });
                continue;
            }
            n++;
            string text = Instructions.Text(s);
            string kind = s.Action == "Keyboard Input" ? "keys" : s.Action.StartsWith("Mouse") && !s.Action.Contains("Wheel") ? "click" : "other";
            string? img = null, quizImg = null;
            double[]? target = null;
            int w = 0, h = 0;
            if (RecordingStore.HasShot(dir, s))
            {
                using var bmp = ImageRender.Load(dir, s);
                w = bmp.Width; h = bmp.Height;
                img = Jpeg(bmp, 1400);
                if (ImageRender.TargetRect(s) is Rectangle t)
                {
                    target = new[] { t.X / (double)w, t.Y / (double)h, t.Width / (double)w, t.Height / (double)h }.Select(v => Math.Round(v, 4)).ToArray();
                    // Only controls small enough to be worth finding make a "click the spot" question.
                    if (kind == "click" && (double)t.Width * t.Height < 0.2 * w * h)
                    {
                        ImageRender.RemoveHighlight(bmp, t);
                        quizImg = Jpeg(bmp, 1400);
                    }
                }
            }
            steps.Add(new
            {
                kind, n, html = Instructions.ToHtml(text, ps), plain = Plain(text),
                why = s.Why, expected = s.Expected, warning = s.Warning, decision = s.Decision, variant = s.Variant,
                img, quizImg, target, w, h,
                keys = kind == "keys" ? Instructions.Tokens(s).Where(t => t.StartsWith('[')).Select(t => t[1..^1]).Distinct().ToList() : null,
                control = s.Element?.Name,
            });
        }
        var first = r.Steps.FirstOrDefault(s => s.Action != "User Comment");
        return new
        {
            title = r.Title ?? (first != null ? $"How to complete the task in {Instructions.AppName(first)}" : "Recorded procedure"),
            app = first != null ? Instructions.AppName(first) : null,
            summary = r.Summary, audience = r.Audience, prerequisites = r.Prerequisites, mistakes = r.Mistakes,
            glossary = r.Glossary, parameters = ps, passMark, steps,
            recorded = r.Started.ToString("MMMM d, yyyy"),
        };
    }

    private static string Jpeg(Bitmap bmp, int maxWidth)
    {
        double scale = Math.Min(1.0, (double)maxWidth / bmp.Width);
        if (scale >= 1.0) return "data:image/jpeg;base64," + Convert.ToBase64String(ImageRender.Encode(bmp, false, 80));
        using var small = new Bitmap(bmp, Math.Max(1, (int)(bmp.Width * scale)), Math.Max(1, (int)(bmp.Height * scale)));
        return "data:image/jpeg;base64," + Convert.ToBase64String(ImageRender.Encode(small, false, 80));
    }

    public static string Build(RecordingResult r, string dir, int passMark, bool scorm)
    {
        var json = JsonSerializer.Serialize(Data(r, dir, passMark), OutputWriter.Json).Replace("</", "<\\/");
        string title = X(r.Title ?? "Training");
        return Template.Replace("{{TITLE}}", title).Replace("{{DATA}}", json).Replace("{{SCORM}}", scorm ? "true" : "false");
    }

    private const string Template = """
<!DOCTYPE html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>{{TITLE}} · Training</title>
<style>
:root{--bg:#f5f6f8;--card:#fff;--ink:#1b2130;--muted:#5f6878;--line:#e2e5eb;--accent:#2563eb;--accent-soft:#e8efff;--ok:#16803c;--ok-soft:#e5f6ec;--bad:#c2341d;--bad-soft:#fdecea;--warn:#a55400;--violet:#7048e8;--shadow:0 1px 2px rgba(16,24,40,.06),0 8px 24px rgba(16,24,40,.06)}
@media (prefers-color-scheme:dark){:root{--bg:#0f1218;--card:#171b23;--ink:#e7eaf0;--muted:#98a1b2;--line:#272d39;--accent:#6b9bff;--accent-soft:#1b2640;--ok:#4cc27a;--ok-soft:#14281c;--bad:#ff7a66;--bad-soft:#32171a;--warn:#f3a64a;--violet:#a58bff;--shadow:none}}
*{box-sizing:border-box}
body{margin:0;background:var(--bg);color:var(--ink);font:16px/1.55 "Segoe UI Variable Text","Segoe UI",system-ui,sans-serif}
header{position:sticky;top:0;z-index:5;background:color-mix(in srgb,var(--bg) 88%,transparent);backdrop-filter:blur(10px);border-bottom:1px solid var(--line)}
.bar{max-width:1180px;margin:0 auto;padding:12px 20px;display:flex;gap:16px;align-items:center;flex-wrap:wrap}
.bar h1{font-size:17px;margin:0;flex:1;min-width:200px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
nav{display:flex;gap:4px;background:var(--card);border:1px solid var(--line);border-radius:10px;padding:3px}
nav button{border:0;background:none;color:var(--muted);font:600 14px inherit;font-family:inherit;padding:7px 14px;border-radius:7px;cursor:pointer}
nav button[aria-selected=true]{background:var(--accent);color:#fff}
main{max-width:1180px;margin:0 auto;padding:24px 20px 64px}
.card{background:var(--card);border:1px solid var(--line);border-radius:14px;box-shadow:var(--shadow)}
.hero{padding:28px 30px;margin-bottom:20px}
.hero h2{font-size:28px;line-height:1.2;margin:0 0 6px}
.hero .meta{color:var(--muted);margin:0 0 14px}
.hero ul{margin:8px 0 0;padding-left:20px}
.pill{display:inline-block;font-size:12px;font-weight:600;padding:2px 9px;border-radius:20px;background:var(--accent-soft);color:var(--accent)}
.btn{border:1px solid var(--line);background:var(--card);color:var(--ink);font:600 15px inherit;font-family:inherit;padding:9px 16px;border-radius:9px;cursor:pointer}
.btn.primary{background:var(--accent);border-color:var(--accent);color:#fff}
.btn:disabled{opacity:.45;cursor:default}
.row{display:flex;gap:10px;align-items:center;flex-wrap:wrap}
.viewer{display:grid;grid-template-columns:minmax(0,1fr) 340px;gap:20px}
@media (max-width:900px){.viewer{grid-template-columns:1fr}}
.stage{position:relative;padding:12px;overflow:hidden}
.shot{position:relative;line-height:0;border-radius:8px;overflow:hidden;border:1px solid var(--line);background:#000}
.shot img{width:100%;display:block;user-select:none;-webkit-user-drag:none}
.ring{position:absolute;border:3px solid #ff7a00;border-radius:6px;box-shadow:0 0 0 4000px rgba(0,0,0,.18);animation:pulse 1.6s ease-in-out infinite;pointer-events:none}
@keyframes pulse{0%,100%{outline:0 solid rgba(255,122,0,.45)}50%{outline:8px solid rgba(255,122,0,0)}}
.side{padding:22px}
.stepno{color:var(--muted);font-size:13px;font-weight:600;text-transform:uppercase;letter-spacing:.06em}
.instr{font-size:20px;line-height:1.4;margin:6px 0 14px}
.fact{border-left:3px solid var(--line);padding:4px 0 4px 12px;margin:10px 0;font-size:15px}
.fact b{display:block;font-size:11px;text-transform:uppercase;letter-spacing:.06em;color:var(--muted)}
.fact.why{border-color:#8aa4d6}.fact.exp{border-color:var(--ok)}.fact.warn{border-color:var(--warn)}.fact.dec{border-color:var(--violet)}
.note{padding:22px 26px;font-size:18px;border-left:5px solid #e9b949}
.progress{height:6px;background:var(--line);border-radius:6px;overflow:hidden;margin:14px 0}
.progress i{display:block;height:100%;background:var(--accent);transition:width .3s}
kbd{font:600 13px/1 "Segoe UI",sans-serif;border:1px solid var(--line);border-bottom-width:2px;border-radius:5px;padding:3px 7px;background:var(--bg);margin:0 1px}
code{font:14px Consolas,monospace;background:var(--bg);border:1px solid var(--line);border-radius:5px;padding:1px 5px}
.ptag{font-size:11px;font-weight:600;color:var(--accent);background:var(--accent-soft);border-radius:8px;padding:1px 6px;margin-left:3px}
.q{padding:26px 28px}
.q h3{font-size:20px;margin:4px 0 16px;line-height:1.35}
.opts{display:grid;gap:10px}
.opt{text-align:left;border:1px solid var(--line);background:var(--card);color:var(--ink);font:15px inherit;font-family:inherit;padding:12px 14px;border-radius:10px;cursor:pointer}
.opt:hover:not(:disabled){border-color:var(--accent)}
.opt.right{border-color:var(--ok);background:var(--ok-soft)}.opt.wrong{border-color:var(--bad);background:var(--bad-soft)}
.hot{cursor:crosshair}
.mark{position:absolute;width:26px;height:26px;margin:-13px 0 0 -13px;border-radius:50%;border:3px solid #fff;box-shadow:0 0 0 2px rgba(0,0,0,.35);pointer-events:none}
.mark.right{background:var(--ok)}.mark.wrong{background:var(--bad)}
.answer{position:absolute;border:3px dashed var(--ok);border-radius:6px;pointer-events:none}
.feedback{margin-top:16px;padding:12px 16px;border-radius:10px;font-size:15px}
.feedback.right{background:var(--ok-soft);color:var(--ok)}.feedback.wrong{background:var(--bad-soft);color:var(--bad)}
.feedback p{margin:4px 0 0;color:var(--ink)}
.order{display:grid;gap:8px;margin:0;padding:0;list-style:none}
.order li{display:flex;gap:10px;align-items:center;border:1px solid var(--line);border-radius:10px;padding:10px 12px;background:var(--card);cursor:grab}
.order li.drag{opacity:.4}
.order li .grip{color:var(--muted)}
.order li.right{border-color:var(--ok)}.order li.wrong{border-color:var(--bad)}
.result{padding:34px;text-align:center}
.score{font-size:64px;font-weight:700;line-height:1;margin:10px 0}
.score.pass{color:var(--ok)}.score.fail{color:var(--bad)}
.cards{display:grid;grid-template-columns:repeat(auto-fill,minmax(260px,1fr));gap:14px}
.flash{perspective:900px;min-height:170px;cursor:pointer}
.flash .in{position:relative;width:100%;height:100%;min-height:170px;transition:transform .45s;transform-style:preserve-3d}
.flash.flip .in{transform:rotateY(180deg)}
.flash .f,.flash .b{position:absolute;inset:0;backface-visibility:hidden;padding:18px;border-radius:14px;border:1px solid var(--line);background:var(--card);box-shadow:var(--shadow);display:flex;flex-direction:column;gap:6px}
.flash .b{transform:rotateY(180deg);background:var(--accent-soft)}
.flash small{color:var(--muted);font-size:11px;text-transform:uppercase;letter-spacing:.06em;font-weight:600}
.flash .t{font-size:17px;font-weight:600}
.empty{color:var(--muted);padding:30px;text-align:center}
.hidden{display:none!important}
</style></head><body>
<header><div class="bar"><h1 id="title"></h1>
<nav role="tablist"><button role="tab" data-tab="learn" aria-selected="true">Learn</button><button role="tab" data-tab="quiz">Quiz</button><button role="tab" data-tab="cards">Flashcards</button></nav></div></header>
<main>
<section id="learn"></section>
<section id="quiz" class="hidden"></section>
<section id="cards" class="hidden"></section>
</main>
<script type="application/json" id="data">{{DATA}}</script>
<script>
const D = JSON.parse(document.getElementById('data').textContent);
const SCORM = {{SCORM}};
const $ = (s, el = document) => el.querySelector(s);
const esc = s => String(s ?? '').replace(/[&<>"]/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'}[c]));
const md = s => esc(s).replace(/\[\[(.+?)\]\]/g, (_, k) => k.split('+').map(x => `<kbd>${x}</kbd>`).join('+')).replace(/\*\*(.+?)\*\*/g, '<b>$1</b>').replace(/`(.+?)`/g, '<code>$1</code>');
const shuffle = a => { a = a.slice(); for (let i = a.length - 1; i > 0; i--) { const j = Math.floor(Math.random() * (i + 1)); [a[i], a[j]] = [a[j], a[i]]; } return a; };
const steps = D.steps.filter(s => s.kind !== 'note');
document.title = D.title + ' · Training';
$('#title').textContent = D.title;

// ------------------------------------------------------------------ SCORM 1.2
const lms = (() => {
  if (!SCORM) return null;
  let w = window;
  for (let i = 0; i < 12 && w; i++) { if (w.API) return w.API; if (w.parent === w) break; w = w.parent; }
  return window.opener?.API ?? null;
})();
if (lms) { try { lms.LMSInitialize(''); if (lms.LMSGetValue('cmi.core.lesson_status') === 'not attempted') lms.LMSSetValue('cmi.core.lesson_status', 'incomplete'); lms.LMSCommit(''); } catch {} }
window.addEventListener('beforeunload', () => { try { lms?.LMSFinish(''); } catch {} });
function report(score, passed) {
  try { localStorage.setItem('steprec-training:' + D.title, JSON.stringify({ score, passed, at: Date.now() })); } catch {}
  if (!lms) return;
  try {
    lms.LMSSetValue('cmi.core.score.min', '0'); lms.LMSSetValue('cmi.core.score.max', '100');
    lms.LMSSetValue('cmi.core.score.raw', String(score));
    lms.LMSSetValue('cmi.core.lesson_status', passed ? 'passed' : 'failed'); lms.LMSCommit('');
  } catch {}
}

// ------------------------------------------------------------------ tabs
document.querySelectorAll('nav button').forEach(b => b.onclick = () => show(b.dataset.tab));
function show(tab) {
  document.querySelectorAll('nav button').forEach(b => b.setAttribute('aria-selected', b.dataset.tab === tab));
  ['learn', 'quiz', 'cards'].forEach(t => $('#' + t).classList.toggle('hidden', t !== tab));
  if (tab === 'quiz' && !$('#quiz').dataset.ready) startQuiz();
  if (tab === 'cards' && !$('#cards').dataset.ready) buildCards();
}

// ------------------------------------------------------------------ Learn
let at = -1;   // -1 = overview
function facts(s) {
  let h = '';
  if (s.why) h += `<div class="fact why"><b>Why</b>${md(s.why)}</div>`;
  if (s.decision) h += `<div class="fact dec"><b>Decision point</b>${md(s.decision)}</div>`;
  if (s.expected) h += `<div class="fact exp"><b>You should see</b>${md(s.expected)}</div>`;
  if (s.warning) h += `<div class="fact warn"><b>Watch out</b>${md(s.warning)}</div>`;
  return h;
}
function ring(s) {
  if (!s.target) return '';
  const [x, y, w, h] = s.target;
  return `<div class="ring" style="left:calc(${x * 100}% - 4px);top:calc(${y * 100}% - 4px);width:calc(${w * 100}% + 8px);height:calc(${h * 100}% + 8px)"></div>`;
}
function renderLearn() {
  const el = $('#learn');
  if (at < 0) {
    const pre = (D.prerequisites ?? []).map(p => `<li>${md(p)}</li>`).join('');
    const params = (D.parameters ?? []).map(p => `<li><code>${esc(p.value)}</code><span class="ptag">${esc(p.name)}</span> ${esc(p.description ?? '')}</li>`).join('');
    const best = (() => { try { return JSON.parse(localStorage.getItem('steprec-training:' + D.title)); } catch { return null; } })();
    el.innerHTML = `<div class="card hero"><span class="pill">${esc(D.app ?? 'Procedure')}</span>
      <h2>${esc(D.title)}</h2><p class="meta">${steps.length} steps · recorded ${esc(D.recorded)}${D.audience ? ' · for ' + esc(D.audience) : ''}</p>
      ${D.summary ? `<p>${md(D.summary)}</p>` : ''}
      ${pre ? `<h3>Before you start</h3><ul>${pre}</ul>` : ''}
      ${params ? `<h3>Information you will need</h3><ul>${params}</ul>` : ''}
      ${best ? `<p class="meta">Last quiz: ${best.score}% (${best.passed ? 'passed' : 'not passed'})</p>` : ''}
      <div class="row" style="margin-top:18px"><button class="btn primary" id="go">Start learning</button><button class="btn" onclick="show('quiz')">Take the quiz</button></div></div>`;
    $('#go').onclick = () => { at = 0; renderLearn(); };
    return;
  }
  const s = D.steps[at];
  const num = D.steps.slice(0, at + 1).filter(x => x.kind !== 'note').length;
  const pct = Math.round(100 * (at + 1) / D.steps.length);
  const nav = `<div class="progress"><i style="width:${pct}%"></i></div>
    <div class="row"><button class="btn" id="prev">← Back</button><button class="btn primary" id="next">${at === D.steps.length - 1 ? 'Finish' : 'Next →'}</button><span style="color:var(--muted);font-size:13px">Arrow keys work too</span></div>`;
  if (s.kind === 'note') {
    el.innerHTML = `<div class="card note"><div class="stepno">Note</div>${s.html}</div>${nav}`;
  } else {
    el.innerHTML = `<div class="viewer"><div class="card stage">${s.img ? `<div class="shot"><img alt="Screenshot for step ${num}" src="${s.img}">${ring(s)}</div>` : '<div class="empty">No screenshot for this step</div>'}</div>
      <div class="card side"><div class="stepno">Step ${num} of ${steps.length}${s.variant ? ' · only when ' + esc(s.variant) : ''}</div>
      <div class="instr">${s.html}</div>${facts(s)}${nav}</div></div>`;
  }
  $('#prev').onclick = () => { at--; renderLearn(); };
  $('#next').onclick = () => { if (at === D.steps.length - 1) { at = -1; show('quiz'); } else at++; renderLearn(); };
}
document.addEventListener('keydown', e => {
  if ($('#learn').classList.contains('hidden') || at < 0) return;
  if (e.key === 'ArrowRight' && at < D.steps.length - 1) { at++; renderLearn(); }
  if (e.key === 'ArrowLeft') { at--; renderLearn(); }
});
renderLearn();

// ------------------------------------------------------------------ Quiz
let quiz = [], qi = 0, points = 0, missed = [];
function makeQuiz() {
  const qs = [];
  for (const s of steps) if (s.quizImg && s.target) qs.push({ type: 'hot', s });
  for (let i = 1; i < steps.length; i++) {
    const others = shuffle(steps.filter((x, j) => j !== i && x.plain !== steps[i].plain)).slice(0, 3);
    if (others.length >= 2) qs.push({ type: 'next', prev: steps[i - 1], s: steps[i], opts: shuffle([steps[i], ...others]) });
  }
  const whys = steps.filter(s => s.why);
  for (const s of whys) {
    const others = shuffle(whys.filter(x => x !== s && x.why !== s.why)).slice(0, 3);
    if (others.length >= 2) qs.push({ type: 'why', s, opts: shuffle([s, ...others]) });
  }
  const picked = [];
  const by = t => shuffle(qs.filter(q => q.type === t));
  picked.push(...by('hot').slice(0, 5), ...by('next').slice(0, 4), ...by('why').slice(0, 3));
  if (steps.length >= 4) {
    const start = Math.floor(Math.random() * Math.max(1, steps.length - 5));
    const seq = steps.slice(start, start + Math.min(6, steps.length));
    picked.push({ type: 'order', seq });
  }
  return shuffle(picked).slice(0, 12);
}
function startQuiz() {
  $('#quiz').dataset.ready = 1;
  quiz = makeQuiz(); qi = 0; points = 0; missed = [];
  if (!quiz.length) { $('#quiz').innerHTML = '<div class="card empty">This recording is too short for a quiz.</div>'; return; }
  renderQ();
}
function head() {
  return `<div class="stepno">Question ${qi + 1} of ${quiz.length}</div><div class="progress"><i style="width:${Math.round(100 * qi / quiz.length)}%"></i></div>`;
}
function feedback(ok, s, extra = '') {
  points += ok ? 1 : 0;
  if (!ok) missed.push(quiz[qi]);
  const why = s?.why ? `<p><b>Why:</b> ${md(s.why)}</p>` : '';
  const exp = s?.expected ? `<p><b>You should see:</b> ${md(s.expected)}</p>` : '';
  return `<div class="feedback ${ok ? 'right' : 'wrong'}"><b>${ok ? 'Correct' : 'Not quite'}</b>${extra}${why}${exp}</div>
    <div class="row" style="margin-top:14px"><button class="btn primary" id="nextq">${qi === quiz.length - 1 ? 'See results' : 'Next question →'}</button></div>`;
}
function wireNext() { $('#nextq').onclick = () => { qi++; qi < quiz.length ? renderQ() : results(); }; $('#nextq').focus(); }
function renderQ() {
  const q = quiz[qi], el = $('#quiz');
  if (q.type === 'hot') {
    el.innerHTML = `<div class="card q">${head()}<h3>Click where you would click to: ${md(q.s.plain)}</h3>
      <div class="shot hot" id="hot"><img alt="Find the control" src="${q.s.quizImg}"></div><div id="fb"></div></div>`;
    $('#hot').onclick = e => {
      const box = $('#hot').getBoundingClientRect();
      const fx = (e.clientX - box.left) / box.width, fy = (e.clientY - box.top) / box.height;
      const [x, y, w, h] = q.s.target, pad = 0.012;
      const ok = fx >= x - pad && fx <= x + w + pad && fy >= y - pad && fy <= y + h + pad;
      $('#hot').onclick = null; $('#hot').classList.remove('hot');
      $('#hot').insertAdjacentHTML('beforeend', `<div class="answer" style="left:${x * 100}%;top:${y * 100}%;width:${w * 100}%;height:${h * 100}%"></div><div class="mark ${ok ? 'right' : 'wrong'}" style="left:${fx * 100}%;top:${fy * 100}%"></div>`);
      $('#fb').innerHTML = feedback(ok, q.s, ok ? '' : `<p>The control is outlined in green${q.s.control ? ': <b>' + esc(q.s.control) + '</b>' : ''}.</p>`);
      wireNext();
    };
  } else if (q.type === 'next' || q.type === 'why') {
    const title = q.type === 'next' ? `You have just done this: <i>${md(q.prev.plain)}</i><br>What do you do next?` : `Why do you do this step: <i>${md(q.s.plain)}</i>`;
    const label = o => q.type === 'next' ? md(o.plain) : md(o.why);
    el.innerHTML = `<div class="card q">${head()}<h3>${title}</h3><div class="opts">${q.opts.map((o, i) => `<button class="opt" data-i="${i}">${label(o)}</button>`).join('')}</div><div id="fb"></div></div>`;
    el.querySelectorAll('.opt').forEach(b => b.onclick = () => {
      const pick = q.opts[+b.dataset.i], ok = pick === q.s;
      el.querySelectorAll('.opt').forEach(x => { x.disabled = true; if (q.opts[+x.dataset.i] === q.s) x.classList.add('right'); });
      if (!ok) b.classList.add('wrong');
      $('#fb').innerHTML = feedback(ok, q.type === 'next' ? q.s : null);
      wireNext();
    });
  } else if (q.type === 'order') {
    let items = shuffle(q.seq);
    while (items.length > 1 && items.every((s, i) => s === q.seq[i])) items = shuffle(q.seq);
    el.innerHTML = `<div class="card q">${head()}<h3>Put these steps in the right order (drag them)</h3><ol class="order" id="ord"></ol>
      <div class="row" style="margin-top:14px"><button class="btn primary" id="check">Check order</button></div><div id="fb"></div></div>`;
    const ol = $('#ord');
    const draw = () => { ol.innerHTML = items.map((s, i) => `<li draggable="true" data-i="${i}"><span class="grip">⋮⋮</span><span>${md(s.plain)}</span></li>`).join(''); wire(); };
    let from = -1;
    const wire = () => ol.querySelectorAll('li').forEach(li => {
      li.ondragstart = () => { from = +li.dataset.i; li.classList.add('drag'); };
      li.ondragend = () => li.classList.remove('drag');
      li.ondragover = e => e.preventDefault();
      li.ondrop = e => { e.preventDefault(); const to = +li.dataset.i; if (from < 0 || from === to) return; const [m] = items.splice(from, 1); items.splice(to, 0, m); from = -1; draw(); };
    });
    draw();
    $('#check').onclick = () => {
      const ok = items.every((s, i) => s === q.seq[i]);
      ol.querySelectorAll('li').forEach((li, i) => { li.draggable = false; li.classList.add(items[i] === q.seq[i] ? 'right' : 'wrong'); });
      $('#check').remove();
      $('#fb').innerHTML = feedback(ok, null, ok ? '' : `<p>Right order: ${q.seq.map((s, i) => `${i + 1}. ${md(s.plain)}`).join('<br>')}</p>`);
      wireNext();
    };
  }
}
function results() {
  const score = Math.round(100 * points / quiz.length), passed = score >= D.passMark;
  report(score, passed);
  const review = missed.filter(q => q.s).map(q => `<li>${md(q.s.plain)}${q.s.why ? ` <span style="color:var(--muted)">— ${md(q.s.why)}</span>` : ''}</li>`).join('');
  $('#quiz').innerHTML = `<div class="card result"><div class="stepno">Your score</div><div class="score ${passed ? 'pass' : 'fail'}">${score}%</div>
    <p>${points} of ${quiz.length} correct · pass mark ${D.passMark}% · <b>${passed ? 'Passed' : 'Not passed yet'}</b></p>
    ${review ? `<div style="text-align:left;max-width:720px;margin:18px auto"><h3>Review these steps</h3><ul>${review}</ul></div>` : ''}
    <div class="row" style="justify-content:center;margin-top:16px"><button class="btn primary" id="again">Try again</button><button class="btn" onclick="show('learn')">Back to learning</button></div></div>`;
  $('#again').onclick = startQuiz;
}

// ------------------------------------------------------------------ Flashcards
function buildCards() {
  $('#cards').dataset.ready = 1;
  const cards = [];
  for (const g of D.glossary ?? []) cards.push({ kind: 'Term', front: esc(g.term), back: esc(g.meaning) });
  for (const s of steps) {
    if (s.why) cards.push({ kind: 'Why?', front: md(s.plain), back: md(s.why) });
    if (s.decision) cards.push({ kind: 'Decision', front: md(s.plain), back: md(s.decision) });
    if (s.warning) cards.push({ kind: 'Pitfall', front: md(s.plain), back: md(s.warning) });
    if (s.keys?.length) cards.push({ kind: 'Keys', front: s.keys.reduce((f, k) => f.split(esc(k)).join('<b>?</b>'), esc(s.plain)), back: s.keys.map(k => k.split('+').map(x => `<kbd>${esc(x)}</kbd>`).join('+')).join(' ') });
  }
  for (const m of D.mistakes ?? []) cards.push({ kind: 'Common mistake', front: 'What is a common mistake here?', back: md(m) });
  $('#cards').innerHTML = cards.length
    ? `<p style="color:var(--muted)">Click a card to turn it over.</p><div class="cards">${shuffle(cards).map(c => `<div class="flash" tabindex="0"><div class="in"><div class="f"><small>${c.kind}</small><div class="t">${c.front}</div></div><div class="b"><small>Answer</small><div>${c.back}</div></div></div></div>`).join('')}</div>`
    : '<div class="card empty">No flashcards yet. Add reasons, decisions or a glossary in the Studio, or run <code>steprec enhance</code>.</div>';
  $('#cards').querySelectorAll('.flash').forEach(f => { f.onclick = () => f.classList.toggle('flip'); f.onkeydown = e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); f.classList.toggle('flip'); } }; });
}
</script></body></html>
""";
}
