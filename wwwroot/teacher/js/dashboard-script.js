const $=s=>document.querySelector(s),$$=s=>[...document.querySelectorAll(s)];
function toast(t){const e=$("#toast");e.textContent=t;e.classList.add("on");clearTimeout(toast.t);toast.t=setTimeout(()=>e.classList.remove("on"),2400)}

/* ---------- sample data (replace with API calls later) ---------- */
const names=["Aira Mendoza","Joshua Dela Cruz","Maria Santos","Carlo Reyes","Bianca Lim","Paolo Garcia","Kyla Ramos","Miguel Torres","Janelle Cruz","Renz Villanueva","Trisha Navarro","Gab Aquino"];
const quizzes=[];   // quizzes live on live-quizzes.html for now

/* ---------- routing ---------- */
const views=["home","classes","detail","reports"];const nv={home:"home",classes:"classes",detail:"classes",reports:"reports"};
let booted=false;
function route(){
  if(!booted)return;
  const h=location.hash.slice(1),v=views.includes(h)?h:"home";
  views.forEach(n=>$("#v-"+n).hidden=n!==v);
  $$(".nav-item[data-v]").forEach(a=>a.classList.toggle("active",a.dataset.v===nv[v]));
  if(v==="classes")drawClasses();
  if(v==="detail")drawDetail();
  if(v==="reports")initReports();
}
addEventListener("hashchange",route);
$$(".nav-item[data-soon]").forEach(a=>a.onclick=e=>{e.preventDefault();toast(a.dataset.soon+" isn't designed yet.")});

/* ---------- sections (the teacher sets these after a quiz) ---------- */
const sections=["BSIT 2-1","BSIT 2-2","BSIT 2-3"];
const roster=names.map((n,i)=>({n,sec:i<6?sections[0]:i<9?sections[1]:""}));
const OFF=[12,-6,4,14,-10,8,-14,2,6,-4,10,-22],seedOf=s=>[...s].reduce((a,c)=>a+c.charCodeAt(0),0);
const scoreOf=(i,q)=>{const d=seedOf(q);return Math.min(100,76+(q?d%7-3:0)+OFF[(i+d)%12])};
const status=a=>a>=75?["fin","On track"]:a>=60?["sch","Needs review"]:["bad","At risk"];
const members=k=>roster.map((r,i)=>({...r,i,avg:scoreOf(i,"")})).filter(r=>r.sec===k);
const mean=a=>Math.round(a.reduce((x,y)=>x+y,0)/a.length);
let cur="";
function makeTable(headers){
  const table=document.createElement("table");
  const thead=document.createElement("thead");
  const hr=document.createElement("tr");
  headers.forEach(h=>{const th=document.createElement("th");th.textContent=h;hr.appendChild(th)});
  thead.appendChild(hr);
  const tbody=document.createElement("tbody");
  table.append(thead,tbody);
  return {table,tbody};
}
function studentRow(x){
  const t=status(x.avg);
  const tr=document.createElement("tr");
  const n=document.createElement("td");
  const b=document.createElement("b");b.textContent=x.n;n.appendChild(b);
  const s=document.createElement("td");s.textContent=x.avg+"%";
  const st=document.createElement("td");
  const chip=document.createElement("span");chip.className="chip "+t[0];chip.textContent=t[1];st.appendChild(chip);
  tr.append(n,s,st);
  return tr;
}
function drawClasses(){
  const cg=$("#cg");cg.innerHTML="";
  [["","No section yet"],...sections.map(x=>[x,x])].filter(([k])=>k||members("").length).forEach(([k,l])=>{
    const m=members(k),avg=m.length?mean(m.map(x=>x.avg)):0;
    const card=document.createElement("button");
    card.type="button";card.className="cc";card.dataset.k=k;
    const h=document.createElement("h2");h.textContent=l;
    const p=document.createElement("p");p.textContent=m.length?m.length+" students":"No students yet";
    card.append(h,p);
    if(m.length){
      const row=document.createElement("div");row.className="row";row.style.marginTop="14px";
      const lb=document.createElement("span");lb.style.color="var(--muted)";lb.textContent="Average score";
      const val=document.createElement("b");val.textContent=avg+"%";
      row.append(lb,val);
      const bar=document.createElement("div");bar.className="bar";bar.style.margin="8px 0 0";
      const fill=document.createElement("i");fill.style.width=avg+"%";bar.appendChild(fill);
      card.append(row,bar);
    }
    card.addEventListener("click",()=>{cur=k;location.hash="detail"});
    cg.appendChild(card);
  });
  const u=members(""),np=$("#np");
  np.hidden=!u.length;np.innerHTML="";
  if(u.length){
    const h=document.createElement("h2");h.textContent="No section yet";
    const p=document.createElement("p");p.style.cssText="color:var(--muted);margin:-8px 0 12px";
    p.textContent=u.length+" students. Change a student’s section from Reports.";
    const t=makeTable(["Student","Average score","Status"]);
    u.forEach(x=>t.tbody.appendChild(studentRow(x)));
    const wrap=document.createElement("div");wrap.className="tw";wrap.appendChild(t.table);
    np.append(h,p,wrap);
  }
}
$("#newc").onclick=()=>{$("#kn").value="";$("#dk").showModal();$("#kn").focus()};
$("#kx").onclick=()=>$("#dk").close();
$("#ks").onclick=()=>{const n=$("#kn").value.trim();if(!n){$("#kn").focus();toast("Add a section name first.");return}
  if(!sections.includes(n))sections.push(n);$("#dk").close();drawClasses();toast("Section created.")};
function drawDetail(){
  const m=members(cur);$("#dn").textContent=cur||"No section yet";
  $("#ds").textContent=`${m.length} students. Change a student's section from Reports.`;
  const db=$("#db");db.innerHTML="";
  if(!m.length){
    const p=document.createElement("p");p.className="empty";
    p.textContent="No students here yet. Place students in this section from Reports.";
    db.appendChild(p);return;
  }
  const t=makeTable(["Student","Average score","Status"]);
  m.forEach(x=>t.tbody.appendChild(studentRow(x)));
  db.appendChild(t.table);
}

/* ---------- reports ---------- */
const miss=[["What does int x = 5 / 2; store in x?",58],["What is the value of 10 % 3?",44],["Which data type holds only true or false?",31],["What does System.out.println do?",27]];
let rows=[];
function optionEl(value,label,selected){
  const o=document.createElement("option");
  if(value!==null)o.value=value;
  o.textContent=label;o.selected=!!selected;
  return o;
}
function initReports(){
  const v=$("#rc").value||"*";
  const rc=$("#rc");rc.innerHTML="";
  rc.append(optionEl("*","All sections"),optionEl("","No section yet"));
  sections.forEach(x=>rc.appendChild(optionEl(x,x)));
  rc.value=v;
  if(!$("#rq").options.length){
    const rq=$("#rq");rq.innerHTML="";
    rq.appendChild(optionEl("","All quizzes"));
    [...new Set(quizzes.filter(x=>x.s==="fin"||x.s==="live").map(x=>x.t))].forEach(t=>rq.appendChild(optionEl(t,t)));
    $("#rc").onchange=$("#rq").onchange=drawReports;
  }
  drawReports();
}
function drawReports(){
  const k=$("#rc").value,q=$("#rq").value,sd=seedOf(q);
  rows=roster.map((r,i)=>({...r,i,avg:scoreOf(i,q),taken:3+(i+sd)%5})).filter(r=>k==="*"||r.sec===k).sort((a,b)=>a.avg-b.avg);
  const av=rows.map(r=>r.avg),has=av.length,none=roster.filter(r=>!r.sec).length;
  $("#rb").hidden=!none;$("#rbt").textContent=`${none} student${none>1?"s have":" has"} no section yet.`;
  const rbs=$("#rbs");rbs.innerHTML="";
  sections.forEach(x=>rbs.appendChild(optionEl(x,x)));
  $("#rs").innerHTML=[[has?mean(av)+"%":"-","Average score"],[has?Math.max(...av)+"%":"-","Highest score"],[has?Math.min(...av)+"%":"-","Lowest score"],[(100-sd%12)+"%","Finished the quiz"]].map(([b,l])=>`<div><b>${b}</b><span>${l}</span></div>`).join("");
  const bk=[["0-59",0,59],["60-69",60,69],["70-79",70,79],["80-89",80,89],["90-100",90,100]].map(([l,a,z])=>[l,av.filter(x=>x>=a&&x<=z).length]);
  const mx=Math.max(1,...bk.map(b=>b[1]));
  $("#rh").innerHTML=bk.map(([l,n])=>`<div><b>${n}</b><i style="height:${n/mx*75}%"></i><small>${l}</small></div>`).join("");
  const rm=$("#rm");rm.innerHTML="";
  miss.map(m=>[m[0],Math.max(5,m[1]+sd%9-4)]).sort((a,b)=>b[1]-a[1]).slice(0,3).forEach(m=>{
    const li=document.createElement("li");
    li.appendChild(document.createTextNode(m[0]));
    li.appendChild(document.createElement("br"));
    const span=document.createElement("span");span.textContent=m[1]+"% of students missed this";
    li.appendChild(span);rm.appendChild(li);
  });
  const rr=$("#rr");rr.innerHTML="";
  if(!has){
    const tr=document.createElement("tr"),td=document.createElement("td");
    td.colSpan=4;td.className="empty";td.textContent="No students match this filter.";
    tr.appendChild(td);rr.appendChild(tr);return;
  }
  rows.forEach(r=>{
    const t=status(r.avg);
    const tr=document.createElement("tr");
    const n=document.createElement("td");
    const b=document.createElement("b");b.textContent=r.n;n.appendChild(b);
    const sc=document.createElement("td");
    const sel=document.createElement("select");
    sel.dataset.i=r.i;
    sel.setAttribute("aria-label","Section for "+r.n);
    sel.appendChild(optionEl("","Not set"));
    sections.forEach(x=>sel.appendChild(optionEl(x,x,x===r.sec)));
    sel.onchange=()=>{roster[+sel.dataset.i].sec=sel.value;drawReports();toast("Section saved.")};
    sc.appendChild(sel);
    const avc=document.createElement("td");avc.textContent=r.avg+"%";
    const st=document.createElement("td");
    const chip=document.createElement("span");chip.className="chip "+t[0];chip.textContent=t[1];st.appendChild(chip);
    tr.append(n,sc,avc,st);rr.appendChild(tr);
  });
}
$("#rba").onclick=()=>{const v=$("#rbs").value;roster.forEach(r=>{if(!r.sec)r.sec=v});drawReports();toast("Sections saved.")};
function csvCell(v){
  let s=String(v==null?"":v);
  if(/^\s*[=+\-@＝＋－＠]|^[\t\r\n]/u.test(s))s="'"+s;
  return '"'+s.replace(/"/g,'""')+'"';
}
$("#exp").onclick=()=>{
  const data=[["Student","Section","Score","Status"],...rows.map(r=>[r.n,r.sec||"Not set",r.avg,status(r.avg)[1]])];
  const csv=data.map(r=>r.map(csvCell).join(",")).join("\r\n");
  const a=document.createElement("a");a.href=URL.createObjectURL(new Blob([csv],{type:"text/csv"}));
  a.download="java-master-results.csv";a.click();toast("CSV exported.");
};

/* ---------- profile dropdown ---------- */
const pb=$("#profileButton"),dm=$("#dropdownMenu");
pb.onclick=e=>{e.stopPropagation();pb.setAttribute("aria-expanded",dm.classList.toggle("open"))};
document.addEventListener("click",e=>{if(!dm.contains(e.target)){dm.classList.remove("open");pb.setAttribute("aria-expanded","false")}});
addEventListener("keydown",e=>{if(e.key==="Escape"){dm.classList.remove("open");pb.setAttribute("aria-expanded","false")}});

/* ---------- Home greeting (typed letter by letter) ---------- */
var TYPING_DELAY = 400, TYPING_SPEED = 40, typingTimer = null;

function setGreeting(text) {
  var el = document.getElementById('greetingText');
  clearTimeout(typingTimer);
  el.setAttribute('aria-label', text);
  el.textContent = '';
  var letters = [];
  text.split('').forEach(function (ch) {
    var span = document.createElement('span');
    span.className = 'greeting-char';
    span.setAttribute('aria-hidden', 'true');
    span.textContent = ch;
    el.appendChild(span);
    letters.push(span);
  });
  drawBubble();
  if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) {
    letters.forEach(function (s) { s.classList.add('shown'); });
    return;
  }
  var i = 0;
  function typeNext() {
    if (i > 0) letters[i - 1].classList.remove('cursor');
    if (i >= letters.length) return;
    letters[i].classList.add('shown', 'cursor');
    i++;
    if (i === letters.length) {
      typingTimer = setTimeout(function () { letters[i - 1].classList.remove('cursor'); }, 1500);
    } else {
      typingTimer = setTimeout(typeNext, TYPING_SPEED);
    }
  }
  typingTimer = setTimeout(typeNext, TYPING_DELAY);
}

function drawBubble() {
  var bubble = document.getElementById('speechBubble');
  var svg = document.getElementById('bubbleShape');
  var path = document.getElementById('bubblePath');
  var k = window.innerWidth / 1920;
  var w = bubble.offsetWidth, h = bubble.offsetHeight;
  var hs = 2 * k, r = 28 * k;
  var d = [
    'M', r + hs, hs,
    'H', w - r - hs,
    'A', r, r, 0, 0, 1, w - hs, r + hs,
    'V', h - r - hs,
    'A', r, r, 0, 0, 1, w - r - hs, h - hs,
    'H', 44 * k,
    'Q', 22 * k, h - hs + 2 * k, -7 * k, h + 4 * k,
    'Q', -1 * k, h - 9 * k, hs, h - 25 * k,
    'V', r + hs,
    'A', r, r, 0, 0, 1, r + hs, hs,
    'Z'
  ].join(' ');
  path.setAttribute('d', d);
  path.setAttribute('stroke-width', 4 * k);
  svg.setAttribute('width', w + 12 * k);
  svg.setAttribute('height', h + 9 * k);
  svg.setAttribute('viewBox', [-12 * k, 0, w + 12 * k, h + 9 * k].join(' '));
}

var hr = new Date().getHours();
function greetingText(name) {
  return 'Good ' + (hr < 12 ? 'morning' : hr < 18 ? 'afternoon' : 'evening') + ', Prof. @' + name + '!';
}

function showBootError(message) {
  var box = document.getElementById('bootError');
  if (!box) return;
  box.textContent = message;
  box.hidden = false;
}

new ResizeObserver(drawBubble).observe(document.getElementById('speechBubble'));
if (document.fonts) document.fonts.ready.then(drawBubble);

async function boot() {
  var me;
  try {
    if (!window.JMTeacher || typeof JMTeacher.requireRole !== 'function') throw new Error('Teacher tools did not load.');
    me = await JMTeacher.requireRole();
  } catch (err) {
    showBootError('Could not load your teacher dashboard. Reload the page to try again.');
    return;
  }
  if (!me) return;
  booted = true;
  setGreeting(greetingText(me.username || 'teacher'));
  route();
}
boot();