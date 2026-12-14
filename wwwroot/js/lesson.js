/* ==========================================================================
   Java Master - lesson engine
   --------------------------------------------------------------------------
   Every lesson page loads this file. It drives the whole lesson:

     1. loads the node and its questions from the API (the payload never
        contains an answer, only what the learner is allowed to see),
     2. renders one question frame at a time,
     3. sends every answer to the server, which decides whether it is right
        and replies with the praise or the correction,
     4. lets the learner retry a question they got wrong,
     5. asks the server to complete the node, which pays the rewards, unlocks
        the next lesson and records the streak.

   The browser never decides whether an answer is correct.
   ========================================================================== */
(function () {
    'use strict';

    var NODE_ID = window.LESSON_NODE_ID;

    var MODEL = {
        wave: '/model/James Gosling wave.webp',
        stand: '/model/James Gosling Standing Up.webp',
        applause: '/model/James Gosling Applause.webp',
        thinking: '/model/James Gosling Thinking.webp',
        drink: '/model/James Gosling Drinking Coffee.webp'
    };

    // Restarts the jump each time, so it plays again for every correct answer.
    function jumpModel() {
        var m = $('model');
        if (!m) return;
        m.classList.remove('jump');
        void m.offsetWidth;   // forces the browser to restart the animation
        m.classList.add('jump');
    }

    /* ---------------------------------------------------------------- state */
    var node = null;        // the node, straight from the server
    var questions = [];     // the questions, in order
    var screen = 'intro';   // 'intro' | 'question' | 'done'
    var qIndex = 0;
    var phase = 'answer';   // 'answer' | 'correct' | 'wrong'
    var sel = null;         // selected option id (multiple choice)
    var bugLine = null;     // the code line the learner picked (find the bug)
    var typed = '';         // free text (fill in the blank)
    var slots = {};         // slot id -> chosen token (fill slots / arrange tokens)
    var slotOrder = [];     // slot ids in the order they appear
    var serverOutput = null;// the output panel, only sent back on a correct answer
    var completion = null;  // the completion payload from the server
    var correcting = false; // true while the learner is fixing a wrong answer
    var busy = false;
    var banks = {};         // question id -> the shuffled arrange-tokens bank

    /* ------------------------------------------------------------- helpers */
    var $ = function (id) { return document.getElementById(id); };
    var esc = function (s) {
        return String(s)
            .replace(/&/g, '&amp;').replace(/</g, '&lt;')
            .replace(/>/g, '&gt;').replace(/"/g, '&quot;');
    };

    // Course authors may use <b>, <em> and <code> in a prompt. Everything else
    // is escaped, so a prompt can never run script. Blank lines become paragraphs.
    function formatPrompt(text) {
        return esc(text || '')
            .replace(/&lt;(\/?)(b|em|code)&gt;/g, '<$1$2>')
            .replace(/\n\n/g, '</p><p>');
    }

    function pref(k) { try { return localStorage.getItem(k) !== 'false'; } catch (e) { return true; } }
    function setPref(k, v) {
        try { localStorage.setItem(k, v); } catch (e) { }
        if (k === 'backgroundMusicEnabled') { v ? playBg() : $('bgMusic').pause(); }
        savePref(k, v);
    }
    function playBg() {
        if (!pref('backgroundMusicEnabled')) return;
        var a = $('bgMusic'); a.volume = .3;
        a.play().catch(function () {
            document.addEventListener('click', function () {
                if (pref('backgroundMusicEnabled')) a.play();
            }, { once: true });
        });
    }
    function sfx(id) {
        if (!pref('soundEffectsEnabled')) return;
        var a = $(id); a.currentTime = 0; a.play().catch(function () { });
    }

    /*
      The account stores the sound settings, so a lesson played on another
      device sounds the same. localStorage is only the copy this page uses to
      start the audio before the account answers, and to keep working offline.
    */
    function prefPatch(k, v) {
        if (k === 'backgroundMusicEnabled') return { musicOn: v };
        if (k === 'soundEffectsEnabled') return { sfxOn: v };
        return null;
    }

    var prefNotes = {};   // key -> the message to keep on screen, if any

    function refreshPrefNote() {
        var message = '';
        Object.keys(prefNotes).forEach(function (k) {
            if (!message && prefNotes[k]) message = prefNotes[k];
        });
        var el = $('prefNote');
        if (!el) return;
        el.textContent = message;
        el.hidden = !message;
    }

    /*
      One save per setting at a time, with only the newest value waiting behind
      it. A burst of clicks therefore cannot land on the server out of order,
      and the last value the learner picked is the one that is stored.
    */
    var prefSaves = {};   // key -> { busy: false, next: null }

    function savePref(k, v) {
        if (!prefPatch(k, v) || typeof JM === 'undefined' || !JM.savePreferences) return;
        var save = prefSaves[k] || (prefSaves[k] = { busy: false, next: null });
        if (save.busy) { save.next = v; return; }
        sendPref(k, v, save);
    }

    function sendPref(k, v, save) {
        save.busy = true;
        JM.savePreferences(prefPatch(k, v)).then(function () {
            prefNotes[k] = '';
            refreshPrefNote();
        }).catch(function (err) {
            // Not fatal: the choice already works in this browser, so say that
            // instead of silently undoing it.
            console.error('Could not save the sound setting', err);
            prefNotes[k] = 'Saved on this device only. Could not reach your account.';
            refreshPrefNote();
        }).then(function () {
            save.busy = false;
            if (save.next !== null) {
                var next = save.next;
                save.next = null;
                sendPref(k, next, save);
            }
        });
    }

    window.addEventListener('jm:preferences-applied', function () {
        var music = pref('backgroundMusicEnabled');
        $('bgT').checked = music;
        $('sfxT').checked = pref('soundEffectsEnabled');
        if (music) playBg();
        else $('bgMusic').pause();
    });

    function openModal(id) { $(id).classList.add('on'); }
    function closeModal(id) { $(id).classList.remove('on'); }
    document.querySelectorAll('.modal').forEach(function (m) {
        m.addEventListener('click', function (e) { if (e.target === m) m.classList.remove('on'); });
    });

    /* ------------------------------------------------------- question parts */
    function payloadOf(q) {
        // The API sends the payload as a JSON string.
        if (typeof q.payload === 'string') {
            try { return JSON.parse(q.payload); } catch (e) { return {}; }
        }
        return q.payload || {};
    }

    // The type of the question on screen, or null when there is none.
    function qType() {
        if (screen !== 'question') return null;
        var q = questions[qIndex];
        return q ? q.type : null;
    }

    function slotsOf(p) {
        var p2 = p.lines || [];
        var ids = [];
        p2.forEach(function (line) {
            line.forEach(function (tok) {
                var m = /^\{\{(\d+)\}\}$/.exec(tok);
                if (m && ids.indexOf(m[1]) < 0) ids.push(m[1]);
            });
        });
        return ids;
    }

    function bankOf(p, type, key) {
        var bank = type === 'ArrangeTokens' ? (p.tokens || []) : (p.bank || []);
        if (type !== 'ArrangeTokens') return bank.slice();
        // The order matters for arrange-tokens, so the tokens are not handed
        // over in order. They are shuffled once per question: doing it again on
        // every render would move the chips while the learner is picking them.
        if (!banks[key]) banks[key] = shuffled(bank);
        return banks[key].slice();
    }

    function shuffled(bank) {
        var copy = bank.slice();
        for (var i = copy.length - 1; i > 0; i--) {
            var j = Math.floor(Math.random() * (i + 1));
            var tmp = copy[i]; copy[i] = copy[j]; copy[j] = tmp;
        }
        return copy;
    }

    function chip(tok) {
        if (tok === '.') return '<span class="dot">.</span>';
        return '<span class="chip">' + esc(tok) + '</span>';
    }

    function slotChip(id) {
        var v = slots[id];
        return v !== undefined
            ? '<span class="chip">' + esc(v) + '</span>'
            : '<span class="chip empty">____</span>';
    }

    function renderLines(lines) {
        return lines.map(function (line) {
            return '<div class="line">' + line.map(function (tok) {
                var m = /^\{\{(\d+)\}\}$/.exec(tok);
                return m ? slotChip(m[1]) : chip(tok);
            }).join('') + '</div>';
        }).join('');
    }

    /*
      The code listing of a find-the-bug question. Every line is a button, and
      the line number the learner picks is the number the server grades on, so
      the lines are counted from 1.
    */
    function renderCode(lines) {
        return lines.map(function (src, i) {
            var n = i + 1;
            var c = 'codeline';
            if (bugLine === n && phase === 'correct') c += ' ok';
            else if (bugLine === n && phase === 'wrong') c += ' bad';
            else if (bugLine === n) c += ' sel';
            return '<button class="' + c + '" ' + (phase !== 'answer' ? 'disabled' : '') +
                ' data-bug-line="' + n + '"><span class="num">' + n + '</span>' +
                '<span class="src">' + esc(src) + '</span></button>';
        }).join('');
    }

    function renderTemplate(template) {
        return template.map(function (tok) {
            var i = tok.indexOf('{{blank}}');
            if (i < 0) return chip(tok);
            var pre = tok.slice(0, i);
            var post = tok.slice(i + 9);
            // The input is wired up with a real event listener in render(), not an
            // inline handler: an inline handler would assign to the global scope
            // and the value would never reach this module.
            // Every typed answer goes through here, in every lesson, so this is
            // where the clipboard is closed off: the answer is usually in the
            // question text, so the field must not accept a paste of it.
            return '<span class="chip in">' + esc(pre) +
                '<input id="tin" ' + (phase === 'answer' ? '' : 'readonly') +
                ' value="' + esc(typed) + '" autocomplete="off" autocorrect="off" autocapitalize="off" spellcheck="false"' +
                ' onpaste="return false" ondrop="return false" oncopy="return false" oncut="return false" oncontextmenu="return false">' +
                esc(post) + '</span>';
        }).join('');
    }

    function workspace(inner, tools, extraClass) {
        var out = (phase === 'correct' && serverOutput)
            ? '<div class="output"><div>Output</div><div>' + esc(serverOutput) + '</div></div>'
            : '';
        var tl = (tools && phase === 'answer')
            ? '<div class="tools"><button data-action="rem"><img src="/icons/remove.png" alt="">Remove</button>' +
              '<button data-action="reset"><img src="/icons/reset.png" alt="">Reset</button></div>'
            : (tools ? '<div class="tools"></div>' : '');
        return '<div class="work' + (extraClass ? ' ' + extraClass : '') + '"><div class="editor"><div class="tab"><img src="/icons/small size java logo.png" alt="">Main.java</div>' +
            '<div class="code">' + inner + '</div>' + tl + '</div>' + out + '</div>';
    }

    /* ------------------------------------------------------------ rendering */
    function render() {
        var st = $('stage');
        var b = $('bubbles');
        b.innerHTML = '';
        var m = $('model');
        m.style.display = screen === 'done' ? 'none' : 'block';
        var img = MODEL.stand;

        $('topBar').style.display = screen === 'done' ? 'none' : 'flex';
        $('progress').style.display = screen === 'question' ? 'flex' : 'none';

        // The finished screen has no top bar and no progress dots, so the
        // room they needed at the top is given back and the panel can sit in
        // the middle of the screen. The finish screen keeps the top bar, so
        // the learner can still go back.
        st.classList.toggle('center', screen === 'done');
        // A listing is taller than the other question bodies, so it starts a
        // little higher and stays clear of the model in the corner.
        st.classList.toggle('listing', screen === 'question' && qType() === 'FindBug');

        if (screen === 'question') {
            $('progress').innerHTML = questions.map(function (_, i) {
                return '<i class="' + (i <= qIndex ? 'on' : '') + '"></i>';
            }).join('');
        }

        if (screen === 'finish') { renderFinish(); return; }

        if (screen === 'intro') {
            img = MODEL.wave;
            m.src = img;
            st.innerHTML = '<div class="text">' +
                '<p>' + formatPrompt(node.introText || '') + '</p>' +
                '</div><button class="btn mid" data-action="start">Next</button>';
            return;
        }

        if (screen === 'done') { renderDone(); return; }

        var q = questions[qIndex];
        var p = payloadOf(q);
        slotOrder = slotsOf(p);
        var body = '';

        if (phase === 'correct') { img = MODEL.applause; b.innerHTML = '<span>' + esc(lastMessage || '') + '</span>'; }
        else if (phase === 'wrong' || correcting) {
            // The correction stays on screen while the learner fixes the answer.
            img = MODEL.thinking;
            b.innerHTML = '<span>Something’s not right</span><span>' + esc(lastMessage || '') + '</span>';
        }
        m.src = img;

        if (q.type === 'MultipleChoice') {
            body = '<div class="opts">' + (p.options || []).map(function (o) {
                var c = 'opt';
                if (phase === 'answer' && sel === o.id) c += ' sel';
                if (sel === o.id && phase === 'correct') c += ' ok';
                if (sel === o.id && phase === 'wrong') c += ' bad';
                return '<button class="' + c + '" ' + (phase !== 'answer' ? 'disabled' : '') +
                    ' data-opt="' + esc(o.id) + '">' + esc(o.text) + '</button>';
            }).join('') + '</div>';
        } else if (q.type === 'FillBlank') {
            body = workspace('<div class="line">' + renderTemplate(p.template || []) + '</div>', false);
        } else if (q.type === 'FindBug') {
            // The listing the learner reads. Which line has the bug is kept on
            // the server, so it is never part of what the browser receives.
            body = workspace(renderCode(p.code || []), false, 'listing');
        } else {
            // FillSlots and ArrangeTokens both fill marked places from a bank of tokens.
            body = workspace(renderLines(p.lines || []), true) +
                '<div class="choices">' + bankOf(p, q.type, q.id).map(function (t) {
                    var used = Object.keys(slots).some(function (k) { return slots[k] === t; });
                    return '<button class="choice" ' + (used || phase !== 'answer' ? 'disabled' : '') +
                        ' data-token="' + esc(t) + '">' + esc(t) + '</button>';
                }).join('') + '</div>';
        }

        st.innerHTML = '<div class="prompt"><p>' + formatPrompt(q.prompt) + '</p></div>' +
            body + '<button class="btn" id="mainBtn"></button>';

        if (q.type === 'FillBlank' && phase === 'answer') {
            var ti = $('tin');
            if (ti) {
                ti.addEventListener('input', function () { typed = ti.value; upd(); });
                ti.focus();
            }
        }
        upd();
    }

    // The finish screen comes between the last question and the completed
    // screen. It is only shown the first time a lesson is finished, so a
    // replay goes straight to the completed screen.
    function renderFinish() {
        var c = completion || {};

        // The name comes from the server's own record of what was just
        // completed, so it can never disagree with the lesson that was played.
        var title = c.title || (node && node.title) || 'the lesson';

        // The first line says the lesson is done and the next one is open.
        // The rest is the lesson's own closing text, which the server owns.
        var outro = (c.outroText || '').split(/\n\n/).filter(function (t) { return t.trim(); });

        $('model').src = MODEL.drink;
        $('stage').innerHTML = '<div class="text finish">' +
            '<p>' + esc('Great Job! You finished ' + title + '. The next lesson is now unlocked.') + '</p>' +
            outro.map(function (t) { return '<p>' + formatPrompt(t) + '</p>'; }).join('') +
            '</div><button class="btn mid" data-action="finishNext">Next</button>';
    }

    function renderDone() {
        var c = completion || {};

        // A lesson that is played for the first time shows what it paid, so
        // the learner can claim the reward. A replay has nothing left to
        // claim, so it gets the plain screen with the closing line instead.
        var first = c.firstTime;

        var body = first
            ? '<div class="rew"><div class="l"><b id="rankName">' + esc(c.rankBefore || 'Starter') + '</b>' +
              '<b id="xpNum">' + (c.xpBefore || 0) + '</b>' +
              '<b>Coins</b><b>+' + (c.coinsEarned || 0) + '</b></div>' +
              '<div class="earn">EARNED<div>' + (c.xpEarned || 0) + ' XP</div></div></div>'
            : '<p class="done-desc">Nice review! Rewards can only be earned once per lesson.</p>';

        $('stage').innerHTML = '<div class="done">' +
            '<img src="/icons/' + (first ? 'victory.png' : 'done.png') + '" alt="">' +
            '<h1>COMPLETED!</h1>' + body +
            '<button class="rbtn" id="rewardBtn">' + (first ? 'Get Reward' : 'Continue') + '</button></div>';
        $('bubbles').innerHTML = '';
        $('bgMusic').pause();
        sfx('completedSound');

        if (!first) return;

        // The XP counts up to the new total, and the rank name changes once it
        // has landed.
        countUp($('xpNum'), c.xpBefore || 0, c.xpAfter || 0, 1200);
        setTimeout(function () {
            var r = $('rankName');
            if (r) r.textContent = c.rankAfter || 'Starter';
        }, 1250);
    }

    // Counts a number up from one value to another.
    function countUp(el, from, to, d) {
        if (!el) return;
        // Someone who asked for less motion gets the number straight away.
        if (window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches) {
            el.textContent = to;
            return;
        }
        var t0 = performance.now();
        (function f(n) {
            var t = Math.min((n - t0) / d, 1);
            var e = 1 - Math.pow(1 - t, 3);
            el.textContent = Math.round(from + (to - from) * e);
            if (t < 1) requestAnimationFrame(f);
        })(t0);
    }

    /* ----------------------------------------------------------- answering */
    function upd() {
        var b = $('mainBtn');
        if (!b) return;
        var q = questions[qIndex];
        if (phase === 'correct') { b.textContent = 'Continue'; b.disabled = false; return; }
        if (phase === 'wrong') { b.textContent = 'Try Again'; b.disabled = false; return; }
        b.textContent = 'Check';
        if (q.type === 'MultipleChoice') {
            b.disabled = sel === null;
        } else if (q.type === 'FindBug') {
            b.disabled = bugLine === null;
        } else if (q.type === 'FillBlank') {
            b.disabled = !typed.trim();
        } else b.disabled = slotOrder.some(function (id) { return slots[id] === undefined; });
    }

    function pick(id) {
        sel = id;
        var opts = payloadOf(questions[qIndex]).options || [];
        document.querySelectorAll('.opt').forEach(function (o, k) {
            o.classList.toggle('sel', !!(opts[k] && opts[k].id === id));
        });
        upd();
    }

    // The learner picked the line they think has the bug.
    function pickBug(line) {
        bugLine = line;
        document.querySelectorAll('.codeline').forEach(function (el) {
            el.classList.toggle('sel', Number(el.dataset.bugLine) === line);
        });
        upd();
    }

    function addTok(token) {
        var q = questions[qIndex];
        var p = payloadOf(q);
        var id = slotOrder.find(function (s) { return slots[s] === undefined; });
        if (!id) return;
        slots[id] = token;
        render();
    }

    function rem() {
        var last = slotOrder.filter(function (s) { return slots[s] !== undefined; }).pop();
        if (last) delete slots[last];
        render();
    }

    function reset() { slots = {}; render(); }

    function answerBody() {
        var q = questions[qIndex];
        if (q.type === 'MultipleChoice') return { optionId: sel };
        if (q.type === 'FillBlank') return { text: typed };
        if (q.type === 'FindBug') return { lineNumber: bugLine };
        if (q.type === 'ArrangeTokens') {
            return { order: slotOrder.map(function (id) { return slots[id]; }) };
        }
        var out = {};
        slotOrder.forEach(function (id) { out[id] = slots[id]; });
        return { slots: out };
    }

    var lastMessage = '';

    function mainAction() {
        if (busy) return;
        if (phase === 'correct') { next(); return; }
        if (phase === 'wrong') { retry(); return; }

        var q = questions[qIndex];
        busy = true;
        api('/learn/questions/' + q.id + '/check', {
            method: 'POST',
            body: JSON.stringify({ nodeId: NODE_ID, answer: answerBody() })
        }).then(function (res) {
            busy = false;
            lastMessage = res.message || '';
            serverOutput = res.output || null;
            correcting = !res.correct;
            phase = res.correct ? 'correct' : 'wrong';
            if (res.correct) { sfx('correctSound'); jumpModel(); } else sfx('wrongSound');
            render();
        }).catch(function (err) {
            busy = false;
            lastMessage = err.message || 'Something went wrong.';
            correcting = true;
            phase = 'wrong';
            render();
        });
    }

    function retry() {
        phase = 'answer';
        // The model goes back to standing and the correction goes away, so the
        // learner sees a clean question again instead of the same wrong answer
        // still being on screen.
        correcting = false;
        lastMessage = '';
        var q = questions[qIndex];
        // Keep the typed text so a small slip does not have to be typed again,
        // but clear the choices so a wrong option is not simply left selected.
        if (q.type === 'MultipleChoice') sel = null;
        if (q.type === 'FindBug') bugLine = null;
        if (q.type === 'FillSlots' || q.type === 'ArrangeTokens') slots = {};
        serverOutput = null;
        render();
    }

    function next() {
        if (qIndex >= questions.length - 1) { finish(); return; }
        qIndex++;
        phase = 'answer';
        correcting = false;
        sel = null;
        bugLine = null;
        typed = '';
        slots = {};
        serverOutput = null;
        lastMessage = '';
        render();
    }

    function startLesson() {
        screen = 'question';
        qIndex = 0;
        phase = 'answer';
        correcting = false;
        sel = null; bugLine = null; typed = ''; slots = {}; serverOutput = null; lastMessage = '';
        render();
    }

    /* ----------------------------------------------------------- completing */
    function finish() {
        busy = true;
        api('/learn/nodes/' + NODE_ID + '/complete', { method: 'POST', body: '{}' })
            .then(function (res) {
                busy = false;
                completion = res;
                // The finish screen is the celebration, and it only happens the
                // first time. A replay goes straight to the completed screen.
                screen = res.firstTime ? 'finish' : 'done';
                render();
            })
            .catch(function (err) {
                busy = false;
                lastMessage = err.message || 'Could not finish the lesson.';
                screen = 'question';
                render();
            });
    }



    var claimed = false;
    function getReward() {
        if (claimed) return;
        claimed = true;
        var b = $('rewardBtn');
        var c = completion || {};
        if ((c.xpEarned || 0) > 0) {
            b.textContent = 'Reward Claimed';
            b.classList.add('claimed');
            b.disabled = true;
            var r = b.getBoundingClientRect();
            coinFx.burst(r.left + r.width / 2, r.top + r.height / 2);
        }
        // The Learn page shows the "+1 Badge" toast when it is told a badge was earned.
        var target = (completion && completion.badgeEarned) ? '/pages/Learn.html?badge=1' : '/pages/Learn.html';
        setTimeout(function () { location.href = target; }, 2300);
    }

    /* -------------------------------------------------------- coin burst */
    var coinFx = JMCoinBurst.create('coins');

    /* ------------------------------------------------------------- exports */
    // One delegated listener handles every button inside the stage. Inline
    // handlers cannot see this module's variables, and they break on tokens
    // that contain quotation marks.
    $('stage').addEventListener('click', function (e) {
        var b = e.target.closest ? e.target.closest('button') : null;
        if (!b || b.disabled) return;
        if (b.dataset.opt) { pick(b.dataset.opt); return; }
        if (b.dataset.bugLine !== undefined) { pickBug(Number(b.dataset.bugLine)); return; }
        if (b.dataset.token !== undefined) { addTok(b.dataset.token); return; }
        if (b.dataset.action === 'start') { startLesson(); return; }
        if (b.dataset.action === 'finishNext') { screen = 'done'; render(); return; }
        if (b.dataset.action === 'rem') { rem(); return; }
        if (b.dataset.action === 'reset') { reset(); return; }
        if (b.dataset.action === 'back') { location.href = '/pages/Learn.html'; return; }
        if (b.id === 'mainBtn') { mainAction(); return; }
        if (b.id === 'rewardBtn') { getReward(); return; }
    });

    window.pick = pick;
    window.pickBug = pickBug;
    window.addTok = addTok;
    window.rem = rem;
    window.reset = reset;
    window.mainAction = mainAction;
    window.getReward = getReward;
    window.startLesson = startLesson;
    window.upd = upd;
    window.openModal = openModal;
    window.closeModal = closeModal;
    window.setPref = setPref;

    /* ---------------------------------------------------------------- boot */

    function boot() {
        $('bgT').checked = pref('backgroundMusicEnabled');
        $('sfxT').checked = pref('soundEffectsEnabled');
        playBg();

        // Ask for the path first. It says whether this node is open, so a locked
        // lesson can be turned away without ever calling the node endpoint and
        // producing a 403 in the console.
        api('/learn/path').then(function (path) {
            var state = null;
            (path || []).forEach(function (s) {
                (s.nodes || []).forEach(function (n) { if (n.id === NODE_ID) state = n.status; });
            });

            if (state === 'Locked') {
                var locked = new Error('This lesson is still locked.');
                locked.status = 403;
                throw locked;
            }
            return api('/learn/nodes/' + NODE_ID).then(function (nodeData) {
                return { path: path, node: nodeData };
            });
        }).then(function (res) {
            var nodeData = res.node;
            node = nodeData;
            questions = nodeData.questions || [];

            var q = questions[0];
            if (q) slotOrder = slotsOf(payloadOf(q));

            render();
        }).catch(function (err) {
            var m = $('model');
            if (m) m.src = MODEL.stand;
            var locked = err.status === 403;
            $('stage').innerHTML = '<div class="text"><p>' +
                (locked ? 'This lesson is still locked.' : 'This lesson could not be loaded.') + '</p><p>' +
                esc(locked ? 'Finish the lesson before it on the path to unlock this one.'
                           : (err.message || '')) +
                '</p></div><button class="btn mid" data-action="back">Back to the path</button>';
        });
    }

    // Run as soon as the DOM is ready. Waiting for window.load lets a slow
// external font or image stop the whole lesson from starting.
if (document.readyState === 'loading') {
  document.addEventListener('DOMContentLoaded', boot);
} else {
  boot();
}
})();
