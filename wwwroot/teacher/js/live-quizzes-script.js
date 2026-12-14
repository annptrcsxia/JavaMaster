const $=s=>document.querySelector(s),$$=s=>[...document.querySelectorAll(s)];
const ini=n=>n.split(" ").map(w=>w[0]).join("").slice(0,2);
function toast(t){const e=$("#toast");e.textContent=t;e.classList.add("on");clearTimeout(toast.t);toast.t=setTimeout(()=>e.classList.remove("on"),2400)}
function el(tag,cls,text){const n=document.createElement(tag);if(cls)n.className=cls;if(text!==undefined)n.textContent=text;return n}

/* ---------- sample data (replace with API calls later) ---------- */
const names=["Aira Mendoza","Joshua Dela Cruz","Maria Santos","Carlo Reyes","Bianca Lim","Paolo Garcia","Kyla Ramos","Miguel Torres","Janelle Cruz","Renz Villanueva","Trisha Navarro","Gab Aquino"];
/* TEMP: localStorage. Replace with API later. */
const LS_KEY="jm_quizzes";
const OVERVIEW="/teacher/html/Quiz-overview.html?id=";
const BUILDER="/teacher/html/Building-quiz.html?id=";
const TYPE_LABELS={"multiple-choice":"Multiple Choice","true-false":"True or False","matching":"Matching Type","fill-blank-code":"Fill in the Blanks Code","drag-drop-code":"Drag and Drop Code"};
const esc=s=>String(s).replace(/[&<>"']/g,c=>({"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;","'":"&#39;"}[c]));
const fmtWhen=ms=>new Date(ms).toLocaleString("en-US",{weekday:"short",month:"short",day:"numeric",hour:"numeric",minute:"2-digit"});
function readStore(){try{return JSON.parse(localStorage.getItem(LS_KEY))||[]}catch(e){return[]}}
let store=[],quizzes=[],loadFailed=false;
async function refresh(){
  try{store=await JM.quizzes();loadFailed=false;return true}
  catch(e){loadFailed=true;return false}
}
function loadQuizzes(){
  return store.map(q=>({id:q.id,t:q.name,p:"Not started",q:q.items,types:q.types||[],s:q.status||"dr",sa:q.scheduledAt,d:q.scheduledAt?fmtWhen(q.scheduledAt):"Not scheduled",cover:q.cover,at:new Date(q.updatedAt).getTime(),arch:q.isArchived}));
}

const qid=new URLSearchParams(location.search).get("id");
const LIVEURL=id=>"/teacher/html/live-quizzes.html?id="+id;
const getQuiz=()=>readStore().find(q=>String(q.id)===qid);
function patchQuiz(id,fn){const l=readStore(),q=l.find(z=>z.id===id);if(q){fn(q);localStorage.setItem(LS_KEY,JSON.stringify(l))}}
function makeCode(q){if(!q.code)patchQuiz(q.id,z=>{z.code=String(Math.floor(100000+Math.random()*900000))});return getQuiz().code}
function setCode(c){$$(".code").forEach(b=>{b.setAttribute("aria-label","Quiz code "+c.split("").join(" "));b.replaceChildren(...c.split("").map(d=>el("i","",d)))})}
function toQ(c){
  const t=c.timer||30,q=esc(c.question);
  if(c.type==="multiple-choice")return{q,o:c.options.map(esc),a:c.correct,t};
  if(c.type==="true-false")return{q,o:["True","False"],a:c.answer?0:1,t};
  if(c.type==="matching")return{q,o:[esc(c.pairs.map(p=>p.item+" → "+p.answer).join(", "))],a:0,t};
  const code=c.parts.map(p=>p.blank!==undefined?"____":p.text).join("").trim().replace(/\s*\n\s*/g," ");
  return{q:q+" <code>"+esc(code)+"</code>",o:[esc(c.answers.join(", "))],a:0,t};
}
let cur=null;
const COVERS=1;   // number of files in /cover/ ("cover 1.jpg", ...)
const label={live:"Live",sch:"Scheduled",dr:"Draft",fin:"Finished"};
let Q=[];
const REPORTS="/teacher/html/teacher-dashboard.html#reports";

/* ---------- routing (this page only) ---------- */
const views=["quizzes","lobby","monitor"];let lobbyT,monT;
function route(){
  clearInterval(lobbyT);clearInterval(monT);
  const h=location.hash.slice(1),v=views.includes(h)?h:"quizzes";
  views.forEach(n=>$("#v-"+n).hidden=n!==v);
  $("#share").hidden=true;
  cur=qid?getQuiz():null;
  if((v==="lobby"||v==="monitor")&&!cur){location.hash="quizzes";toast("Pick a quiz first.");return}
  if(v==="quizzes")refresh().then(ok=>{drawQuizzes();if(!ok&&store.length)toast("Couldn't refresh quizzes.")});
  if(v==="lobby")startLobby();
  if(v==="monitor")startMonitor();
}
addEventListener("hashchange",route);
$$(".nav-item[data-soon]").forEach(a=>a.onclick=e=>{e.preventDefault();toast(a.dataset.soon+" isn't designed yet.")});

/* ---------- quiz list (cards + table) ---------- */
let filter="all",sortKey="newest",qMenu=null;
const SORTS={
  newest:(a,b)=>b.at-a.at,
  oldest:(a,b)=>a.at-b.at,
  az:(a,b)=>a.t.localeCompare(b.t,undefined,{sensitivity:"base",numeric:true}),
  za:(a,b)=>b.t.localeCompare(a.t,undefined,{sensitivity:"base",numeric:true})
};
const HREF={live:"#monitor",sch:"#lobby",fin:REPORTS,dr:"#quizzes"};

function closeQMenu(){if(!qMenu)return;qMenu.panel.hidden=true;qMenu.btn.setAttribute("aria-expanded","false");qMenu=null}
function toggleQMenu(btn,panel){
  const was=qMenu&&qMenu.panel===panel;closeQMenu();if(was)return;
  panel.hidden=false;btn.setAttribute("aria-expanded","true");qMenu={btn,panel};
}
document.addEventListener("click",e=>{if(qMenu&&!qMenu.panel.contains(e.target)&&!qMenu.btn.contains(e.target))closeQMenu()});
addEventListener("keydown",e=>{if(e.key==="Escape")closeQMenu()});
function menuItem(text,icon,fn){
  const b=el("button","",text);b.type="button";b.setAttribute("role","menuitem");
  const i=el("img");i.src=icon;i.alt="";b.appendChild(i);
  b.onclick=()=>{closeQMenu();fn()};return b;
}

function quizCard(x){
  const card=el("article","quiz-card");
  const cover=el("img","quiz-cover");cover.src="/cover/cover "+x.cover+".jpg";cover.alt="";
  const btn=el("button","quiz-menu","⋮");btn.type="button";
  btn.setAttribute("aria-label","Options for "+x.t);btn.setAttribute("aria-haspopup","menu");btn.setAttribute("aria-expanded","false");
  const panel=el("div","pop-menu card-menu");panel.setAttribute("role","menu");panel.hidden=true;
  panel.append(
    menuItem("Edit","/icons/edit.png",()=>{location.href=BUILDER+x.id}),
    menuItem("Archive","/icons/archive.png",async()=>{
      try{
        await JM.archiveQuiz(x.id,true);
        const ok=await refresh();drawQuizzes();
        toast(ok?"Quiz archived.":"Quiz archived. The list couldn't refresh.");
      }catch(e){toast(e.message||"Couldn't archive quiz.")}
    })
  );
  btn.onclick=()=>toggleQMenu(btn,panel);
  const info=el("div","quiz-info"),h=el("h3","quiz-name"),link=el("a","quiz-link",x.t);
  link.href=OVERVIEW+x.id;
  h.appendChild(link);
  const tags=el("div","quiz-tags");
  tags.append(el("span","quiz-chip",x.q+(x.q===1?" Item":" Items")));
  x.types.slice(0,2).forEach(t=>tags.append(el("span","quiz-chip",TYPE_LABELS[t]||t)));
  if(x.types.length>2)tags.append(el("span","quiz-chip","+"+(x.types.length-2)));
  info.append(h,tags);
  card.append(cover,btn,panel,info);
  return card;
}

const EMPTY_HINT=$("#qe").textContent;
function showListMessage(message){
  $("#quizEmpty").hidden=true;$("#quizTools").hidden=true;$("#quizGrid").hidden=true;$("#qtable").hidden=false;
  $("#tabs").replaceChildren();$("#qb").innerHTML="";$("#qtable .tw").hidden=true;
  $("#qe").textContent=message;$("#qe").hidden=false;
}
function drawQuizzes(){
  closeQMenu();
  quizzes=loadQuizzes();
  const all=quizzes.filter(x=>!x.arch),has=all.length>0,failed=loadFailed&&!has;
  $("#quizEmpty").hidden=has||failed;$("#quizTools").hidden=!has;$("#quizGrid").hidden=!has;$("#qtable").hidden=!has&&!failed;
  if(failed){showListMessage("Couldn't load quizzes. Refresh the page to try again.");return}
  $("#qtable .tw").hidden=false;$("#qe").textContent=EMPTY_HINT;
  $("#quizGrid").replaceChildren(...[...all].sort(SORTS[sortKey]).map(quizCard));
  const tabs=[["all","All"],["live","Live"],["sch","Scheduled"],["dr","Drafts"],["fin","Finished"]];
  $("#tabs").innerHTML=tabs.map(([k,l])=>`<button aria-pressed="${filter===k}" data-k="${k}">${l}</button>`).join("");
  $$("#tabs button").forEach(b=>b.onclick=()=>{filter=b.dataset.k;drawQuizzes()});
  const rows=all.filter(x=>filter==="all"||x.s===filter);
  $("#qe").hidden=rows.length>0||!has;
  $("#qb").innerHTML=rows.map(x=>{
    const act={live:'<a class="btn sm" href="/teacher/html/live quiz - monitor quiz.html?id='+x.id+'">Monitor</a>',sch:(x.sa&&new Date(x.sa).toDateString()===new Date().toDateString())?'<a class="btn sm" href="/pages/Loading-screen.html?to=share&id='+x.id+'">Share code</a>':'<a class="btn ghost sm" href="'+OVERVIEW+x.id+'">View</a>',dr:'<a class="btn ghost sm" href="'+BUILDER+x.id+'">Edit</a>',fin:'<a class="btn ghost sm" href="'+REPORTS+'">View results</a>'}[x.s];
    return `<tr><td><b>${esc(x.t)}</b><small>${x.p}</small></td><td>${x.q}</td><td><span class="chip ${x.s}">${label[x.s]}</span></td><td>${x.d}</td><td style="text-align:right">${act}</td></tr>`}).join("");
  $$("#qb [data-t]").forEach(b=>b.onclick=()=>toast(b.dataset.t));
}

$("#qSortBtn").onclick=()=>toggleQMenu($("#qSortBtn"),$("#qSortMenu"));
$("#qSortMenu").onclick=e=>{
  const b=e.target.closest("[data-sort]");if(!b)return;
  sortKey=b.dataset.sort;
  $$("#qSortMenu [data-sort]").forEach(x=>x.setAttribute("aria-checked",String(x===b)));
  closeQMenu();drawQuizzes();
};

/* create quiz */
$("#newq").onclick=$("#createQuizBtn").onclick=()=>{location.href="/pages/Loading-screen.html?to=quiz"};
$("#cx").onclick=()=>$("#dc").close();
$("#sv").onclick=()=>{
  const t=$("#nt").value.trim();if(!t){$("#nt").focus();toast("Add a quiz title first.");return}
  quizzes.unshift({id:Date.now(),t,p:"Not started",q:0,s:"dr",d:"Not scheduled",cover:1+Math.floor(Math.random()*COVERS),at:Date.now()});
  $("#dc").close();filter="all";drawQuizzes();toast("Draft saved.")};

/* ---------- lobby ---------- */
let roomCode="";
function startLobby(){
  let n=0;$("#jn").innerHTML="";$("#go").disabled=true;$("#jc").textContent="0 of 12";
  const cnt=cur.cards.length+(cur.cards.length===1?" item":" items");
  roomCode=makeCode(cur);setCode(roomCode);
  $("#v-lobby .head h1").textContent=cur.name;
  $("#v-lobby .head p").textContent=cnt+". Timer is set per item. Waiting for students.";
  $(".qc").textContent=cur.name+", "+cnt;
  lobbyT=setInterval(()=>{
    if(n>=12){clearInterval(lobbyT);return}
    $("#jn").insertAdjacentHTML("beforeend",`<span><b class="av">${ini(names[n])}</b>${names[n]}</span>`);
    n++;$("#jc").textContent=n+" of 12";$("#go").disabled=false},900);
}
$("#go").onclick=()=>{patchQuiz(cur.id,z=>{z.status="live"});location.hash="monitor"};

/* ---------- live monitor ---------- */
let qi,t,T,ans,dist,rev,st;
function startMonitor(){
  Q=cur.cards.map(toQ);
  $("#v-monitor .head h1").textContent=cur.name;
  qi=0;st=names.map(n=>({n,s:0,c:null}));loadQ();
  monT=setInterval(tick,1000);
}
function loadQ(){
  t=T=Q[qi].t;ans=0;dist=Q[qi].o.map(()=>0);rev=false;st.forEach(s=>s.c=null);
  $("#qn").textContent=`Question ${qi+1} of ${Q.length}`;
  $("#qq").innerHTML=Q[qi].q;$("#nx").textContent="Reveal answer";
  $("#opts").innerHTML=Q[qi].o.map((o,i)=>`<div class="opt" id="o${i}"><i></i><span class="k">${"ABCD"[i]}</span><span>${o}</span><b>0</b></div>`).join("");
  draw();
}
function tick(){
  if(rev)return;t--;
  const free=st.filter(s=>s.c===null);
  for(let k=0;k<Math.min(free.length,Math.floor(Math.random()*4));k++){
    const s=free[k],c=Math.random()<.6?Q[qi].a:Math.floor(Math.random()*Q[qi].o.length);s.c=c;dist[c]++;ans++}
  if(t<=0||ans>=12)reveal();draw();
}
function reveal(){
  if(rev)return;rev=true;t=Math.max(t,0);
  st.forEach(s=>{if(s.c===Q[qi].a)s.s+=100});
  $("#nx").textContent=qi<Q.length-1?"Next question":"Finish quiz";
}
function draw(){
  $("#tt").textContent=t;$("#tb").style.width=(t/T*100)+"%";
  $("#ac").textContent=`${ans} of 12 answered`;
  const mx=Math.max(1,...dist);
  Q[qi].o.forEach((_,i)=>{const e=$("#o"+i);e.querySelector("i").style.width=(dist[i]/mx*100)+"%";
    e.querySelector("b").textContent=dist[i];
    e.classList.toggle("right",rev&&i===Q[qi].a);e.classList.toggle("dim",rev&&i!==Q[qi].a)});
  $("#lb").innerHTML=[...st].sort((a,b)=>b.s-a.s).slice(0,5).map((s,i)=>`<li><span class="n">${i+1}</span><span>${s.n}</span><em>${s.s} XP</em></li>`).join("");
}
$("#nx").onclick=()=>{
  if(!rev){reveal();draw();return}
  if(qi<Q.length-1){qi++;loadQ()}else finish();
};
function finish(){clearInterval(monT);if(cur)patchQuiz(cur.id,z=>{z.status="fin";z.finishedAt=Date.now()});location.hash="quizzes";toast("Quiz finished.")}
$("#end").onclick=()=>$("#de").showModal();
$("#ek").onclick=()=>$("#de").close();
$("#ey").onclick=()=>{$("#de").close();finish()};

/* ---------- share window ---------- */
const closeShare=()=>{$("#share").hidden=true;$("#shr").focus()};
$("#shr").onclick=()=>{$("#share").hidden=false;$("#shc").focus()};
$("#shx").onclick=$("#shd").onclick=closeShare;
addEventListener("keydown",e=>{if(e.key==="Escape"&&!$("#share").hidden)closeShare()});
$("#shc").onclick=()=>(navigator.clipboard?navigator.clipboard.writeText(roomCode):Promise.reject()).then(()=>toast("Code copied."),()=>toast("Couldn't copy. Select the code and copy it."));

/* ---------- profile dropdown ---------- */
const pb=$("#profileButton"),dm=$("#dropdownMenu");
pb.onclick=e=>{e.stopPropagation();pb.setAttribute("aria-expanded",dm.classList.toggle("open"))};
document.addEventListener("click",e=>{if(!dm.contains(e.target)){dm.classList.remove("open");pb.setAttribute("aria-expanded","false")}});
addEventListener("keydown",e=>{if(e.key==="Escape"){dm.classList.remove("open")}});

async function boot(){
  if(!window.JMTeacher||typeof JMTeacher.requireRole!=="function")throw new Error("Teacher tools did not load.");
  const me=await JMTeacher.requireRole();
  if(!me)return;
  route();
}
boot().catch(e=>{
  $("#v-quizzes").hidden=false;
  showListMessage("Couldn't open Live Quizzes. Reload the page to try again.");
  toast(e.message||"Couldn't open Live Quizzes.");
});