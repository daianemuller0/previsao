// Utilitários chamados pelo Blazor via JS interop.
window.appPrint = () => window.print();

// Rolagem suave até uma seção da página Conversão, descontando a altura REAL do topo
// fixo e da barra de filtros (que muda com chips e com a largura da tela).
window.cvIr = (id) => {
    const el = document.getElementById(id);
    if (!el) return;
    const fb = document.querySelector('.cvx-fb');
    const tb = parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--topbar-h')) || 60;
    // O "top" da barra fixa já inclui o topbar (e, no modo apresentação, o cabeçalho congelado).
    const topo = fb ? (parseFloat(getComputedStyle(fb).top) || tb) : tb;
    const off = topo + (fb ? fb.offsetHeight : 0) + 12;
    window.scrollTo({ top: el.getBoundingClientRect().top + window.scrollY - off, behavior: 'smooth' });
};

// Largura útil (px CSS) dos cartões de gráfico da Conversão. O Blazor usa o valor como largura do
// viewBox, para que o texto dos gráficos SVG saia no tamanho escrito em qualquer monitor (sem crescer
// a 1920 px nem encolher a 1366 px). Observa o contêiner do layout, que sobrevive à troca para o relatório.
window.cvLargura = (function () {
    let ro = null, ref = null, t = 0, ult = 0;
    function medir() {
        const c = document.querySelector('.cvx .cvx-sec .cvx-card');
        if (!c) return 0;
        const cs = getComputedStyle(c);
        return Math.round(c.clientWidth - (parseFloat(cs.paddingLeft) || 0) - (parseFloat(cs.paddingRight) || 0));
    }
    function avisar() {
        clearTimeout(t);
        t = setTimeout(() => {
            const w = medir();
            if (w > 0 && ref && Math.abs(w - ult) >= 16) { ult = w; ref.invokeMethodAsync('CvLargura', w).catch(() => { }); }
        }, 150);
    }
    return {
        observar(dotnet) {
            ref = dotnet;
            const cvx = document.querySelector('.cvx');
            if (!cvx) return 0;
            if (!ro) {
                ro = new ResizeObserver(avisar);
                ro.observe(cvx.parentElement || cvx);
            }
            ult = medir();
            return ult;
        },
        parar() { if (ro) ro.disconnect(); ro = null; ref = null; clearTimeout(t); }
    };
})();

// Relatório executivo (Conversão): papel A4 horizontal só enquanto o relatório está aberto.
window.cvRelatorio = (abrir) => {
    const id = 'cvx-page-style';
    const antigo = document.getElementById(id);
    if (antigo) antigo.remove();
    if (!abrir) return;
    const st = document.createElement('style');
    st.id = id;
    st.textContent = '@page { size: A4 landscape; margin: 8mm; }';
    document.head.appendChild(st);
};

window.appDownload = (fileName, mime, base64) => {
    const a = document.createElement('a');
    a.href = `data:${mime};base64,${base64}`;
    a.download = fileName;
    document.body.appendChild(a);
    a.click();
    a.remove();
};

// Abre um rascunho de e-mail no cliente padrão (mailto:) sem navegar a página.
// Usado no envio de follow-ups em massa (o usuário revisa e envia).
window.openMail = (url) => {
    const a = document.createElement('a');
    a.href = url;
    a.style.display = 'none';
    document.body.appendChild(a);
    a.click();
    a.remove();
};

// Copia texto para a área de transferência (modelo de e-mail do follow-up).
window.copyText = async (text) => {
    try {
        if (navigator.clipboard && window.isSecureContext) { await navigator.clipboard.writeText(text); return true; }
    } catch (e) { }
    try {
        const ta = document.createElement('textarea');
        ta.value = text; ta.style.position = 'fixed'; ta.style.opacity = '0';
        document.body.appendChild(ta); ta.focus(); ta.select();
        const ok = document.execCommand('copy'); ta.remove(); return ok;
    } catch (e) { return false; }
};

// Alterna o recolhimento da sidebar guardando a preferência do usuário.
window.appToggleSidebar = (collapsed) => {
    try { localStorage.setItem('hsf-sidebar', collapsed ? '1' : '0'); } catch { }
};
window.appSidebarState = () => {
    try { return localStorage.getItem('hsf-sidebar') === '1'; } catch { return false; }
};

// Modo apresentação: tela cheia + ROLAGEM LENTA e contínua, para o dashboard
// ficar passando numa TV. Rola alguns pixels por segundo, faz uma pausa no fim
// e volta ao topo. Sai com Esc, ao fechar a tela cheia ou clicando de novo.
window.presentation = (function () {
    let raf = null, running = false, pausado = false;
    let pos = 0, ultimo = 0, pausaAte = 0, voltarAoTopo = false;
    const PPS = 22;          // pixels por segundo — devagar, dá para ler
    const PAUSA = 4000;      // ms parado no fim antes de voltar ao topo

    function maxScroll() {
        const doc = document.scrollingElement || document.documentElement;
        return Math.max(0, doc.scrollHeight - window.innerHeight);
    }

    // A barra de controle é desenhada pelo Blazor e fica escondida por CSS: aqui
    // só entram e saem classes. Inserir botão pela mão em página do Blazor é
    // pedir para o próximo render apagá-lo.
    function marcar() {
        const c = document.documentElement.classList;
        c.toggle('apresentando', running);
        c.toggle('apresentacao-pausada', running && pausado);
    }

    function passo(agora) {
        if (!running) return;
        const dt = ultimo ? (agora - ultimo) : 0;
        ultimo = agora;

        // Pausado: o laço continua vivo (para retomar na hora), mas a página não
        // anda — e a pausa do fim não corre enquanto está parado.
        if (pausado) {
            if (pausaAte > agora) pausaAte += dt;
            raf = requestAnimationFrame(passo);
            return;
        }

        if (agora < pausaAte) { raf = requestAnimationFrame(passo); return; }

        if (voltarAoTopo) {
            voltarAoTopo = false;
            pos = 0;
            window.scrollTo({ top: 0, behavior: 'smooth' });
            raf = requestAnimationFrame(passo);
            return;
        }

        const fim = maxScroll();
        pos += (dt / 1000) * PPS;
        if (pos >= fim) {
            // Chegou ao fim: espera um pouco e recomeça de cima.
            pos = fim;
            window.scrollTo(0, pos);
            pausaAte = agora + PAUSA;
            voltarAoTopo = true;
        } else {
            window.scrollTo(0, pos);
        }
        raf = requestAnimationFrame(passo);
    }

    function onFsChange() { if (!document.fullscreenElement) stop(); }
    function onKey(e) {
        if (e.key === 'Escape') { stop(); return; }
        // Espaço pausa e retoma, como em qualquer player.
        if (e.key === ' ' || e.code === 'Space') {
            const alvo = e.target;
            const digitando = alvo && (alvo.tagName === 'INPUT' || alvo.tagName === 'TEXTAREA' || alvo.isContentEditable);
            if (digitando) return;
            e.preventDefault();
            alternarPausa();
        }
    }

    function start() {
        if (running) { stop(); return; }
        const el = document.documentElement;
        if (el.requestFullscreen) { try { el.requestFullscreen(); } catch (e) { } }
        running = true; pausado = false;
        pos = 0; ultimo = 0; pausaAte = 0; voltarAoTopo = false;
        window.scrollTo(0, 0);
        document.addEventListener('fullscreenchange', onFsChange);
        document.addEventListener('keydown', onKey);
        marcar();
        raf = requestAnimationFrame(passo);
    }

    function stop() {
        running = false; pausado = false;
        if (raf) { cancelAnimationFrame(raf); raf = null; }
        document.removeEventListener('fullscreenchange', onFsChange);
        document.removeEventListener('keydown', onKey);
        marcar();
        if (document.fullscreenElement && document.exitFullscreen) { try { document.exitFullscreen(); } catch (e) { } }
    }

    // Pausa mantém a apresentação de pé, só congela a rolagem: quem está
    // comentando um gráfico não quer perder a tela cheia nem voltar ao topo.
    function alternarPausa() {
        if (!running) return;
        pausado = !pausado;
        ultimo = 0;              // não pula ao retomar
        pos = window.scrollY || window.pageYOffset || pos;
        marcar();
    }

    return { start, stop, alternarPausa };
})();

// Comando por voz (Web Speech API · Edge/Chrome). Escuta em pt-BR e manda o
// texto reconhecido para o componente Blazor (ApplyVoiceCommand), que interpreta
// e aplica os filtros. Callbacks de status/parcial alimentam o indicador na tela.
window.voicefilter = (function () {
    let rec = null, ref = null, active = false;
    function supported() { return 'webkitSpeechRecognition' in window || 'SpeechRecognition' in window; }
    function start(dotref) {
        ref = dotref || ref;
        if (!supported()) { if (ref) ref.invokeMethodAsync('VoiceStatus', 'unsupported'); return; }
        if (active) { stop(); return; }
        const SR = window.SpeechRecognition || window.webkitSpeechRecognition;
        rec = new SR();
        rec.lang = 'pt-BR';
        rec.interimResults = true;
        rec.continuous = false;
        rec.maxAlternatives = 1;
        active = true;
        if (ref) ref.invokeMethodAsync('VoiceStatus', 'listening');
        rec.onresult = e => {
            let fin = '', interim = '';
            for (let i = e.resultIndex; i < e.results.length; i++) {
                const r = e.results[i];
                if (r.isFinal) fin += r[0].transcript; else interim += r[0].transcript;
            }
            if (interim && ref) ref.invokeMethodAsync('VoiceInterim', interim);
            if (fin && ref) ref.invokeMethodAsync('ApplyVoiceCommand', fin);
        };
        rec.onerror = e => { if (ref) ref.invokeMethodAsync('VoiceStatus', 'error:' + (e && e.error ? e.error : '')); };
        rec.onend = () => { active = false; if (ref) ref.invokeMethodAsync('VoiceStatus', 'idle'); };
        try { rec.start(); } catch (err) { active = false; }
    }
    function stop() { active = false; if (rec) { try { rec.stop(); } catch (e) { } } }

    // Não dispara push-to-talk enquanto o foco está num campo de digitação.
    function inField() {
        const el = document.activeElement;
        if (!el) return false;
        const tag = (el.tagName || '').toLowerCase();
        return tag === 'input' || tag === 'textarea' || tag === 'select' || el.isContentEditable;
    }
    // Segure a tecla (padrão: barra de espaço) por HOLD_MS para ATIVAR a voz.
    // Soltar antes disso cancela; depois de ativada, o reconhecimento roda sozinho.
    const HOLD_MS = 3000;
    let pttKey = 'Space', pttTimer = null, pttArmed = false, pttBound = false;
    function pushToTalk(key, dotref) {
        ref = dotref || ref;
        if (key) pttKey = key;
        if (pttBound) return;
        pttBound = true;
        window.addEventListener('keydown', e => {
            if ((e.key !== pttKey && e.code !== pttKey) || inField()) return;
            e.preventDefault();                       // impede a rolagem enquanto segura
            if (e.repeat || pttTimer || pttArmed) return;
            if (ref) ref.invokeMethodAsync('VoiceStatus', 'arming');
            pttTimer = setTimeout(() => {
                pttTimer = null; pttArmed = true;
                start(ref);                           // ativa após 3s de tecla segurada
            }, HOLD_MS);
        });
        window.addEventListener('keyup', e => {
            if (e.key !== pttKey && e.code !== pttKey) return;
            if (pttTimer) {                           // soltou antes dos 3s → cancela
                clearTimeout(pttTimer); pttTimer = null;
                if (ref) ref.invokeMethodAsync('VoiceStatus', 'idle');
            }
            pttArmed = false;
        });
    }
    return { start, stop, supported, pushToTalk };
})();

// Cross-filter genérico: delega cliques de qualquer elemento com data-xf-dim
// dentro de um container para o componente Blazor (ApplyCrossFilter).
window.xfilter = (function () {
    const bound = {};
    function init(rootId, ref) {
        const root = document.getElementById(rootId);
        if (!root) return;
        if (root._xfRef !== undefined) { root._xfRef = ref || root._xfRef; return; }
        root._xfRef = ref || null;
        root.addEventListener('click', e => {
            const el = e.target.closest && e.target.closest('[data-xf-dim]');
            if (!el || !root._xfRef) return;
            const dim = el.getAttribute('data-xf-dim');
            const val = el.getAttribute('data-xf-val');
            if (dim && val !== null) root._xfRef.invokeMethodAsync('ApplyCrossFilter', dim, val);
        });
    }
    return { init };
})();

// ---- Mapa-múndi interativo (tooltip, zoom com a roda, arrastar p/ mover) ----
window.worldMap = (function () {
    function estado(id) {
        const wrap = document.getElementById(id);
        return wrap ? wrap.__wm : null;
    }
    function apply(s) { s.inner.style.transform = `translate(${s.tx}px, ${s.ty}px) scale(${s.scale})`; }
    function zoomAt(s, factor, clientX, clientY) {
        const ns = Math.min(Math.max(s.scale * factor, 1), 14);
        factor = ns / s.scale;
        const r = s.wrap.getBoundingClientRect();
        const px = clientX - r.left, py = clientY - r.top;
        s.tx = px - factor * (px - s.tx);
        s.ty = py - factor * (py - s.ty);
        s.scale = ns;
        if (ns === 1) { s.tx = 0; s.ty = 0; }
        apply(s);
    }
    function init(id, ref) {
        const wrap = document.getElementById(id);
        if (!wrap) return;
        const inner = wrap.querySelector('.worldmap-inner');
        if (!inner) return;

        // O estado mora NO ELEMENTO. Guardá-lo num mapa por id fazia o mapa
        // parar de responder ao voltar para a página: o id continuava o mesmo,
        // mas o <div> era outro e os eventos ficavam presos ao antigo.
        if (wrap.__wm) {
            const s = wrap.__wm;
            s.inner = inner;
            if (ref) s.ref = ref;
            apply(s);
            return;
        }

        const s = { wrap, inner, scale: 1, tx: 0, ty: 0, drag: null, ref: ref || null, moved: 0, alvo: null };
        wrap.__wm = s;
        inner.style.transformOrigin = '0 0';
        let tip = wrap.querySelector('.wm-tip');
        if (!tip) { tip = document.createElement('div'); tip.className = 'wm-tip'; wrap.appendChild(tip); }

        wrap.addEventListener('mousemove', e => {
            const p = e.target.closest && e.target.closest('path[data-country]');
            if (p && !s.drag) {
                const v = p.getAttribute('data-value');
                tip.innerHTML = `<div class="wm-tip-name">${p.getAttribute('data-country')}</div>` +
                    (v ? `<div class="wm-tip-v">${v}</div><div class="wm-tip-p">${p.getAttribute('data-pct')} · ${p.getAttribute('data-metric') || ''}</div>`
                       : `<div class="wm-tip-p">sem dados no recorte</div>`);
                tip.style.display = 'block';
                const r = wrap.getBoundingClientRect();
                let x = e.clientX - r.left + 14, y = e.clientY - r.top + 14;
                if (x + tip.offsetWidth > r.width) x = e.clientX - r.left - tip.offsetWidth - 14;
                if (y + tip.offsetHeight > r.height) y = e.clientY - r.top - tip.offsetHeight - 14;
                tip.style.left = x + 'px'; tip.style.top = y + 'px';
            } else { tip.style.display = 'none'; }
        });
        wrap.addEventListener('mouseleave', () => { tip.style.display = 'none'; });
        wrap.addEventListener('wheel', e => { e.preventDefault(); zoomAt(s, e.deltaY < 0 ? 1.2 : 1 / 1.2, e.clientX, e.clientY); }, { passive: false });

        wrap.addEventListener('pointerdown', e => {
            // Guarda QUAL país estava sob o cursor: depois de capturar o ponteiro
            // o clique é entregue no wrapper, não no <path>, e procurar pelo
            // e.target do clique não acharia mais o país.
            s.alvo = (e.target.closest && e.target.closest('path[data-xf-val]')) || null;
            s.drag = { x: e.clientX, y: e.clientY, tx: s.tx, ty: s.ty, capturado: false, id: e.pointerId };
            s.moved = 0;
            tip.style.display = 'none';
        });
        wrap.addEventListener('pointermove', e => {
            if (!s.drag) return;
            s.moved = Math.max(s.moved, Math.abs(e.clientX - s.drag.x) + Math.abs(e.clientY - s.drag.y));
            // Só vira arraste depois de sair do lugar: assim um clique simples
            // nunca captura o ponteiro e o navegador entrega o click normalmente.
            if (!s.drag.capturado) {
                if (s.moved <= 4) return;
                s.drag.capturado = true;
                try { wrap.setPointerCapture(s.drag.id); } catch (_) { }
                wrap.classList.add('grabbing');
            }
            s.tx = s.drag.tx + (e.clientX - s.drag.x);
            s.ty = s.drag.ty + (e.clientY - s.drag.y);
            apply(s);
        });
        const end = () => {
            if (!s.drag) return;
            if (s.drag.capturado) { try { wrap.releasePointerCapture(s.drag.id); } catch (_) { } }
            s.drag = null;
            wrap.classList.remove('grabbing');
        };
        wrap.addEventListener('pointerup', end);
        wrap.addEventListener('pointercancel', end);

        // Clique num país (sem arrastar) dispara o cross-filter no componente.
        wrap.addEventListener('click', e => {
            if (s.moved > 6 || !s.ref) return;
            const p = (e.target.closest && e.target.closest('path[data-xf-val]')) || s.alvo;
            const val = p && p.getAttribute('data-xf-val');
            if (val) s.ref.invokeMethodAsync('ApplyCrossFilter', 'country', val);
        });
        // Duplo clique fora de qualquer país (oceano / país sem dados): limpa
        // todos os filtros da página — a saída rápida depois de ir clicando.
        wrap.addEventListener('dblclick', e => {
            if (!s.ref) return;
            const p = (e.target.closest && e.target.closest('path[data-xf-val]')) || s.alvo;
            if (p) return;
            s.ref.invokeMethodAsync('ClearAllFilters');
        });
        apply(s);
    }
    function zoom(id, factor) {
        const s = estado(id); if (!s) return;
        const r = s.wrap.getBoundingClientRect();
        zoomAt(s, factor, r.left + r.width / 2, r.top + r.height / 2);
    }
    function reset(id) { const s = estado(id); if (!s) return; s.scale = 1; s.tx = 0; s.ty = 0; apply(s); }
    return { init, zoom, reset };
})();

// ---------------------------------------------------------------------------
// Reordenar por arraste: barras de um gráfico (vertical) e colunas de uma
// tabela (horizontal, arrastando o cabeçalho).
//
// Regra de ouro: o DOM é do Blazor. Durante o arraste só mexemos em CLASSES
// (que o Blazor reescreve no próximo render, sem estrago); a nova ordem é
// calculada em memória e devolvida ao componente, que redesenha a lista já
// ordenada. Mover nós de verdade embaralharia o diff do Blazor.
// ---------------------------------------------------------------------------
window.dragOrder = (function () {
    function itens(box) { return Array.from(box.querySelectorAll('[data-key]')); }
    function limpar(box) {
        itens(box).forEach(x => x.classList.remove('co-drag', 'co-before', 'co-after'));
    }

    // metodo   = método [JSInvokable] que recebe (chave, ordem)
    // horizontal = true para cabeçalho de tabela (antes/depois pelo eixo X)
    function init(id, ref, chave, metodo, horizontal) {
        const box = document.getElementById(id);
        if (!box) return;
        if (box.__co) { box.__co.ref = ref; box.__co.chave = chave; return; }

        const st = { ref, chave, metodo: metodo || 'SaveChartOrder', horizontal: !!horizontal, key: null, alvo: null, depois: false };
        box.__co = st;

        box.addEventListener('dragstart', e => {
            const it = e.target.closest('[data-key]');
            if (!it || !box.contains(it)) return;
            st.key = it.getAttribute('data-key');
            st.alvo = null;
            it.classList.add('co-drag');
            e.dataTransfer.effectAllowed = 'move';
            try { e.dataTransfer.setData('text/plain', st.key); } catch (_) { }
        });

        box.addEventListener('dragover', e => {
            if (st.key === null) return;
            e.preventDefault();
            e.dataTransfer.dropEffect = 'move';
            const over = e.target.closest('[data-key]');
            if (!over || !box.contains(over) || over.getAttribute('data-key') === st.key) return;
            const r = over.getBoundingClientRect();
            st.alvo = over.getAttribute('data-key');
            st.depois = st.horizontal
                ? (e.clientX - r.left) > r.width / 2
                : (e.clientY - r.top) > r.height / 2;
            itens(box).forEach(x => x.classList.remove('co-before', 'co-after'));
            over.classList.add(st.depois ? 'co-after' : 'co-before');
        });

        function soltar() {
            const key = st.key, alvo = st.alvo, depois = st.depois;
            st.key = null; st.alvo = null;
            limpar(box);
            if (key === null || alvo === null || !st.ref) return;

            const ordem = itens(box).map(x => x.getAttribute('data-key'));
            const de = ordem.indexOf(key);
            if (de < 0) return;
            ordem.splice(de, 1);
            let para = ordem.indexOf(alvo);
            if (para < 0) return;
            if (depois) para++;
            ordem.splice(para, 0, key);
            st.ref.invokeMethodAsync(st.metodo, st.chave, ordem);
        }

        box.addEventListener('drop', e => { e.preventDefault(); soltar(); });
        box.addEventListener('dragend', () => { st.alvo = null; st.key = null; limpar(box); });
        box.addEventListener('dragleave', e => {
            if (!box.contains(e.relatedTarget)) itens(box).forEach(x => x.classList.remove('co-before', 'co-after'));
        });
    }
    return { init };
})();

// Compatibilidade: gráficos continuam chamando chartOrder.init(id, ref, chave).
window.chartOrder = {
    init: (id, ref, chave) => window.dragOrder.init(id, ref, chave, 'SaveChartOrder', false)
};

// Colunas de tabela: arrasta o <th> e devolve a nova ordem ao componente.
window.colOrder = {
    init: (id, ref, tabela) => window.dragOrder.init(id, ref, tabela, 'SaveColumnOrder', true)
};

// ---------------------------------------------------------------------------
// Ampliar um painel de gráfico.
//
// Não usa a tela cheia do navegador: ela esconderia a barra de filtros, que é
// justamente o que a pessoa quer continuar mexendo com o gráfico grande. O
// painel vira um bloco fixo que ocupa a tela ABAIXO do topo e dos filtros — a
// altura deles é medida na hora, porque a barra de filtros muda de altura
// conforme quebra em mais linhas.
//
// Só mexe em CLASSES de elementos que o Blazor já criou; não insere nem move
// nós, senão o diff do Blazor se perderia.
// ---------------------------------------------------------------------------
window.appAmpliar = function (btn) {
    const card = btn.closest('.xcard, .panel');
    if (!card) return;
    if (card.classList.contains('zoom-card')) { window.appAmpliarSair(); return; }

    window.appAmpliarSair();                       // um painel ampliado por vez

    // Sobe a página primeiro: com ela rolada, a barra de filtros pode estar em
    // qualquer altura, e a medida sairia errada.
    window.scrollTo(0, 0);

    // Onde termina o que precisa continuar visível (topo + barra de filtros).
    const barra = document.querySelector('.filterbar');
    const topo = document.querySelector('.topbar');
    let y = 0;
    if (barra) y = Math.max(y, barra.getBoundingClientRect().bottom);
    else if (topo) y = Math.max(y, topo.getBoundingClientRect().bottom);
    document.documentElement.style.setProperty('--zoom-top', Math.round(Math.max(y, 0)) + 'px');

    // O menu lateral continua visível: o painel começa onde a área de conteúdo
    // começa (e o menu pode estar recolhido, então a largura é medida também).
    const conteudo = document.querySelector('.content') || document.querySelector('.main-col');
    const x = conteudo ? Math.max(0, conteudo.getBoundingClientRect().left) : 0;
    document.documentElement.style.setProperty('--zoom-left', Math.round(x) + 'px');

    card.classList.add('zoom-card');
    document.body.classList.add('zoom-mode');
    document.addEventListener('keydown', sairComEsc);
};

window.appAmpliarSair = function () {
    document.querySelectorAll('.zoom-card').forEach(c => c.classList.remove('zoom-card'));
    document.body.classList.remove('zoom-mode');
    document.removeEventListener('keydown', sairComEsc);
};

function sairComEsc(e) { if (e.key === 'Escape') window.appAmpliarSair(); }

// ---------------------------------------------------------------------------
// Régua de rolagem horizontal ACIMA da tabela.
//
// Com dezenas de colunas, a barra nativa fica no rodapé: para deslocar as
// colunas a pessoa precisa descer a lista inteira. Aqui um segundo trilho fica
// no topo, sincronizado nos dois sentidos com o container real.
//
// Feito com dois elementos que o Blazor já criou (a régua vem no markup), sem
// inserir nós — o DOM é dele.
// ---------------------------------------------------------------------------
window.appRolagemTopo = function (idRegua, idTabela) {
    const regua = document.getElementById(idRegua);
    const tabela = document.getElementById(idTabela);
    if (!regua || !tabela) return;

    const medida = regua.firstElementChild;
    if (!medida) return;

    // Largura do conteúdo: é o que define o tamanho do "polegar" da régua.
    const ajustar = () => {
        medida.style.width = tabela.scrollWidth + 'px';
        // Sem rolagem horizontal, a régua não tem por que aparecer.
        regua.style.display = tabela.scrollWidth > tabela.clientWidth + 1 ? '' : 'none';
    };
    ajustar();

    if (regua.__sync) { regua.__sync(); return; }   // já ligado: só remede

    let de = null;                                  // evita o eco de um no outro
    regua.addEventListener('scroll', () => {
        if (de === 'tabela') { de = null; return; }
        de = 'regua'; tabela.scrollLeft = regua.scrollLeft;
    });
    tabela.addEventListener('scroll', () => {
        if (de === 'regua') { de = null; return; }
        de = 'tabela'; regua.scrollLeft = tabela.scrollLeft;
    });
    window.addEventListener('resize', ajustar);
    regua.__sync = ajustar;
};

// ---------------------------------------------------------------------------
// Tamanho da letra de tudo. Guardado por máquina (localStorage): é preferência
// de quem está olhando a tela, não do cadastro da pessoa.
// ---------------------------------------------------------------------------
window.appFonte = (function () {
    const MIN = 80, MAX = 160, PASSO = 10, CHAVE = 'hsf-fonte';

    function ler() {
        try { return Math.min(MAX, Math.max(MIN, parseInt(localStorage.getItem(CHAVE) || '100', 10))); }
        catch { return 100; }
    }
    function aplicar(v) {
        document.documentElement.style.zoom = v === 100 ? '' : (v / 100);
        const rot = document.getElementById('fonte-nivel');
        if (rot) rot.textContent = v + '%';
    }
    function mudar(delta) {
        const v = Math.min(MAX, Math.max(MIN, ler() + delta * PASSO));
        try { localStorage.setItem(CHAVE, String(v)); } catch { }
        aplicar(v);
    }
    // Ao carregar a página, restaura o tamanho escolhido.
    document.addEventListener('DOMContentLoaded', () => aplicar(ler()));
    return { mudar, aplicar, ler };
})();

// ---------------------------------------------------------------------------
// Painel montável da Visão Executiva.
//
// Cada peça é um elemento com data-pnl. A posição e a largura vêm de uma
// preferência gravada por usuário, no formato "chave:largura|chave:largura".
// Aplicar é só mexer em style.order e style.gridColumn — nada de mover nós,
// que o DOM é do Blazor.
//
// No modo organizar: arrastar move a peça e o duplo clique alterna entre meia
// largura e largura inteira.
// ---------------------------------------------------------------------------
window.appLayout = (function () {
    let ref = null, organizando = false;

    function board() { return document.getElementById('exec-board'); }
    function pecas() {
        const b = board();
        return b ? Array.from(b.querySelectorAll('[data-pnl]')) : [];
    }

    // "chave:12|outra:6" → Map(chave → largura)
    function ler(pref) {
        const m = new Map();
        (pref || '').split('|').filter(Boolean).forEach(par => {
            const [k, l] = par.split(':');
            // largura 0 = gráfico oculto (Personalizar › olho)
            if (k) m.set(k, l === '0' ? 0 : Math.max(3, Math.min(12, parseInt(l, 10) || 12)));
        });
        return m;
    }

    function aplicar(pref) {
        const m = ler(pref);
        const chaves = Array.from(m.keys());
        const todas = pecas();
        const k = el => el.getAttribute('data-pnl');
        // Peça que não está na preferência (ex.: criada numa versão nova) entra
        // logo depois da peça que vem antes dela no HTML — e não no fim da
        // página, onde ninguém a encontraria.
        const ordem = todas.filter(el => chaves.includes(k(el)))
                           .sort((a, b) => chaves.indexOf(k(a)) - chaves.indexOf(k(b)));
        if (chaves.length) {
            todas.forEach((el, i) => {
                if (chaves.includes(k(el))) return;
                let antes = -1;
                for (let j = i - 1; j >= 0 && antes < 0; j--) antes = ordem.indexOf(todas[j]);
                ordem.splice(antes + 1, 0, el);
            });
        }
        todas.forEach(el => {
            const i = ordem.indexOf(el);
            el.style.order = i >= 0 ? i : 999;
            const larg = m.get(k(el));
            el.style.gridColumn = larg ? 'span ' + larg : '';
            el.style.display = larg === 0 ? 'none' : '';
            if (larg === 0) el.setAttribute('data-pz-oculto', '1'); else el.removeAttribute('data-pz-oculto');
        });
    }

    // Ordem atual = ordem visual (o que está na tela), com a largura de cada um.
    function serializar() {
        return pecas()
            .slice()
            .sort((a, b) => (parseInt(a.style.order || 999, 10)) - (parseInt(b.style.order || 999, 10)))
            .map(el => {
                if (el.hasAttribute('data-pz-oculto')) return el.getAttribute('data-pnl') + ':0';
                const span = (el.style.gridColumn || '').match(/span\s+(\d+)/);
                const cls = el.classList.contains('c6') ? 6 : 12;
                return el.getAttribute('data-pnl') + ':' + (span ? span[1] : cls);
            })
            .join('|');
    }

    function gravar() {
        if (ref) ref.invokeMethodAsync('SaveLayout', serializar());
    }

    // ---- modo organizar ----
    // A largura é alternada com DUPLO CLIQUE na peça, não por um botão criado
    // aqui: inserir um filho a mais num elemento do Blazor bagunça o diff dele
    // no próximo render. Zero nós novos, zero conflito.
    function organizar(ligado, dotref) {
        ref = dotref || ref;
        const b = board();
        if (!b) return;
        organizando = ligado;
        b.classList.toggle('organizando', ligado);
        pecas().forEach(el => { el.draggable = ligado; });
    }

    // ---- arraste (grade: decide antes/depois pelo eixo que separa as peças) ----
    function ligar(dotref, pref) {
        ref = dotref || ref;
        const b = board();
        if (!b) return;
        aplicar(pref);
        if (b.__lay) return;
        b.__lay = true;

        let arrastando = null, alvo = null, depois = false;

        b.addEventListener('dragstart', e => {
            if (!organizando) return;
            const el = e.target.closest('[data-pnl]');
            if (!el) return;
            arrastando = el; alvo = null;
            el.classList.add('co-drag');
            e.dataTransfer.effectAllowed = 'move';
            try { e.dataTransfer.setData('text/plain', el.getAttribute('data-pnl')); } catch (_) { }
        });

        b.addEventListener('dragover', e => {
            if (!arrastando) return;
            e.preventDefault();
            const el = e.target.closest('[data-pnl]');
            if (!el || el === arrastando) return;
            const r = el.getBoundingClientRect();
            // Peça larga: decide por cima/baixo. Peça estreita ao lado de outra:
            // decide por esquerda/direita.
            depois = r.width < b.clientWidth * 0.7
                ? (e.clientX - r.left) > r.width / 2
                : (e.clientY - r.top) > r.height / 2;
            alvo = el;
            pecas().forEach(x => x.classList.remove('co-before', 'co-after'));
            el.classList.add(depois ? 'co-after' : 'co-before');
        });

        function soltar() {
            pecas().forEach(x => x.classList.remove('co-drag', 'co-before', 'co-after'));
            if (!arrastando || !alvo) { arrastando = null; alvo = null; return; }

            const ordem = pecas()
                .slice()
                .sort((x, y) => (parseInt(x.style.order || 999, 10)) - (parseInt(y.style.order || 999, 10)));
            const de = ordem.indexOf(arrastando);
            ordem.splice(de, 1);
            let para = ordem.indexOf(alvo);
            if (depois) para++;
            ordem.splice(para, 0, arrastando);
            ordem.forEach((el, i) => { el.style.order = i; });

            arrastando = null; alvo = null;
            gravar();
        }
        b.addEventListener('drop', e => { e.preventDefault(); soltar(); });
        b.addEventListener('dragend', () => soltar());

        b.addEventListener('dblclick', e => {
            if (!organizando) return;
            const el = e.target.closest('[data-pnl]');
            if (!el) return;
            const meia = (el.style.gridColumn || '').includes('span 6');
            el.style.gridColumn = 'span ' + (meia ? 12 : 6);
            gravar();
        });
    }

    // ---- Personalizar: painel lateral com a lista dos gráficos -------------
    // Mudar a ordem (arrastar ou setas), a largura (meia/inteira) e ocultar.
    // Cada mudança vale na hora e é gravada para o usuário (SaveLayout). O
    // painel é montado aqui, fora do DOM do Blazor.
    function rotulo(el) {
        const fixos = { kpis: 'Indicadores (KPIs)', hero: 'Destaque', insights: 'Insights', atencao: 'Atenção executiva',
                        funil: 'Funil de vendas por etapa', 'funil-indicadas': 'Funil das indicadas', top10: 'Top 10 oportunidades',
                        'tabela-oportunidades': 'Tabela de oportunidades' };
        if (fixos[el.getAttribute('data-pnl')]) return fixos[el.getAttribute('data-pnl')];
        const t = el.querySelector('.xsec-t, .st-title, .panel-title, .xcard-title, .fb-sum-k, .kpi-label');
        let txt = '';
        if (t) {
            for (const n of t.childNodes) {
                if (n.nodeType === 3) txt += n.textContent;
                else if (n.nodeType === 1 && !n.matches('.hint, .xsec-s, .st-sub, svg, button')) txt += n.textContent;
            }
        }
        txt = txt.replace(/\s+/g, ' ').trim();
        if (txt) return txt;
        const k = el.getAttribute('data-pnl') || '';
        const nomes = { kpis: 'Indicadores (KPIs)', hero: 'Destaque', insights: 'Insights', atencao: 'Atenção executiva' };
        return nomes[k] || k.replace(/[-_]/g, ' ').replace(/^./, c => c.toUpperCase());
    }
    function ehSecao(el) { return el.matches('.xsec, .section-head'); }
    function largura(el) {
        const span = (el.style.gridColumn || '').match(/span\s+(\d+)/);
        return span ? parseInt(span[1], 10) : (el.classList.contains('c6') ? 6 : 12);
    }
    function ordenadas() {
        return pecas().slice().sort((a, b) => (parseInt(a.style.order || 999, 10)) - (parseInt(b.style.order || 999, 10)));
    }

    let gaveta = null;
    function fechar() { if (gaveta) { gaveta.remove(); gaveta = null; } }

    function personalizar(dotref) {
        ref = dotref || ref;
        fechar();
        if (!board()) return;
        // Garante uma ordem numérica estável antes de mexer.
        ordenadas().forEach((el, i) => { el.style.order = i; });

        gaveta = document.createElement('div');
        gaveta.className = 'pz-wrap';
        gaveta.innerHTML =
            '<div class="pz-fundo"></div>' +
            '<aside class="pz" role="dialog" aria-label="Personalizar a página">' +
            '  <header class="pz-h"><div><b>Personalizar a página</b><small>Mude a ordem, a largura e o que aparece. Só muda para você.</small></div>' +
            '  <button class="pz-x" title="Fechar" aria-label="Fechar">✕</button></header>' +
            '  <div class="pz-dica"><span>⠿</span> Arraste pela alça ou use as setas · <b>½</b> meia largura · <b>▭</b> inteira · 👁 mostrar/ocultar</div>' +
            '  <ol class="pz-lista"></ol>' +
            '  <footer class="pz-f"><button class="btn-ghost pz-reset">Restaurar padrão</button><button class="btn-primary pz-ok">Concluir</button></footer>' +
            '</aside>';
        document.body.appendChild(gaveta);
        const lista = gaveta.querySelector('.pz-lista');

        function mudou() { gravar(); desenhar(); }
        function mover(el, delta) {
            const o = ordenadas(); const i = o.indexOf(el); const j = i + delta;
            if (j < 0 || j >= o.length) return;
            o.splice(i, 1); o.splice(j, 0, el);
            o.forEach((x, n) => { x.style.order = n; });
            el.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
            mudou();
        }
        let arrastado = null;

        function desenhar() {
            lista.innerHTML = '';
            const o = ordenadas();
            o.forEach((el, i) => {
                const oculto = el.hasAttribute('data-pz-oculto');
                const sec = ehSecao(el);
                const temLarg = el.classList.contains('c6') || el.classList.contains('c12');
                const li = document.createElement('li');
                li.className = 'pz-item' + (sec ? ' pz-sec' : '') + (oculto ? ' pz-off' : '');
                li.draggable = true;
                li.innerHTML =
                    '<span class="pz-grip" title="Arraste para mudar a ordem">⠿</span>' +
                    '<span class="pz-nome"></span>' +
                    (temLarg ? '<span class="pz-larg"><button data-l="6" title="Meia largura">½</button><button data-l="12" title="Largura inteira">▭</button></span>' : '') +
                    '<button class="pz-b pz-up" title="Subir">▲</button><button class="pz-b pz-down" title="Descer">▼</button>' +
                    '<button class="pz-b pz-olho" title="' + (oculto ? 'Mostrar' : 'Ocultar') + '">' + (oculto ? '🙈' : '👁') + '</button>';
                li.querySelector('.pz-nome').textContent = (sec ? 'Seção · ' : '') + rotulo(el);
                if (temLarg) li.querySelector('.pz-larg [data-l="' + (largura(el) <= 6 ? 6 : 12) + '"]').classList.add('on');
                li.querySelector('.pz-up').disabled = i === 0;
                li.querySelector('.pz-down').disabled = i === o.length - 1;
                li.querySelector('.pz-up').onclick = () => mover(el, -1);
                li.querySelector('.pz-down').onclick = () => mover(el, 1);
                li.querySelector('.pz-olho').onclick = () => {
                    const agora = !el.hasAttribute('data-pz-oculto');
                    if (agora) el.setAttribute('data-pz-oculto', '1'); else el.removeAttribute('data-pz-oculto');
                    el.style.display = agora ? 'none' : '';
                    mudou();
                };
                li.querySelectorAll('.pz-larg button').forEach(b => b.onclick = () => {
                    el.style.gridColumn = 'span ' + b.getAttribute('data-l');
                    mudou();
                });
                li.addEventListener('mouseenter', () => el.classList.add('pz-alvo'));
                li.addEventListener('mouseleave', () => el.classList.remove('pz-alvo'));
                li.addEventListener('dragstart', e => { arrastado = el; li.classList.add('pz-drag'); try { e.dataTransfer.setData('text/plain', ''); e.dataTransfer.effectAllowed = 'move'; } catch (_) { } });
                li.addEventListener('dragend', () => { if (arrastado) gravar(); arrastado = null; desenhar(); });
                li.addEventListener('dragover', e => {
                    if (!arrastado || arrastado === el) return;
                    e.preventDefault();
                    const r = li.getBoundingClientRect();
                    const depois = (e.clientY - r.top) > r.height / 2;
                    const o2 = ordenadas(); o2.splice(o2.indexOf(arrastado), 1);
                    let j = o2.indexOf(el); if (depois) j++;
                    o2.splice(j, 0, arrastado);
                    o2.forEach((x, n) => { x.style.order = n; });
                    lista.querySelectorAll('.pz-item').forEach(x => x.classList.remove('pz-antes', 'pz-depois'));
                    li.classList.add(depois ? 'pz-depois' : 'pz-antes');
                });
                li.addEventListener('drop', e => { e.preventDefault(); });
                lista.appendChild(li);
            });
        }
        desenhar();

        gaveta.querySelector('.pz-fundo').onclick = fechar;
        gaveta.querySelector('.pz-x').onclick = fechar;
        gaveta.querySelector('.pz-ok').onclick = fechar;
        gaveta.querySelector('.pz-reset').onclick = () => {
            if (!confirm('Voltar a página para a disposição original?')) return;
            pecas().forEach(el => { el.style.order = ''; el.style.gridColumn = ''; el.style.display = ''; el.removeAttribute('data-pz-oculto'); });
            aplicar('');
            if (ref) ref.invokeMethodAsync('SaveLayout', '');
            ordenadas().forEach((el, i) => { el.style.order = i; });
            desenhar();
        };
        document.addEventListener('keydown', function esc(e) { if (e.key === 'Escape') { fechar(); document.removeEventListener('keydown', esc); } });
    }

    return { ligar, aplicar, organizar, personalizar };
})();

// ---------------------------------------------------------------------------
// Avisa o servidor quando a aba está sendo FECHADA de verdade.
//
// O programa roda sem janela e se encerra quando ninguém está mais usando. Só
// que o servidor enxerga apenas o socket sumindo — e ele some tanto quando a
// pessoa fecha o navegador quanto quando a VPN oscila, o computador dorme ou a
// página recarrega. Este aviso é o que separa os dois casos: com ele, o
// encerramento é rápido; sem ele, o programa espera bem mais, supondo que a aba
// continua aberta e a conexão é que caiu.
//
// "pagehide" em vez de "beforeunload": dispara também quando a aba é fechada
// pelo gerenciador do navegador e não trava a saída da página. Quando o
// navegador guarda a página para voltar depois (persisted), não é saída.
// sendBeacon porque a requisição precisa sobreviver à página que morre.
// ---------------------------------------------------------------------------
addEventListener('pagehide', function (e) {
    if (e.persisted) return;
    try { navigator.sendBeacon('/app/saindo'); } catch (_) { }
});

// ---------------------------------------------------------------------------
// Volta sozinho depois de uma ausência longa (almoço, reunião, máquina
// bloqueada).
//
// Quando a conexão cai, o Blazor tenta reconectar algumas vezes e desiste em
// meio minuto — e o circuito da aba é descartado no servidor pouco depois. Quem
// volta duas horas mais tarde encontra a tela travada com o aviso de reconexão,
// mesmo com o programa vivo, e precisa saber que basta um F5.
//
// Aqui a página faz isso por conta própria: assim que o Blazor desiste, ela
// pergunta ao servidor se ele ainda está de pé e recarrega quando ele responde.
// Se estiver fora, continua perguntando — a tela volta assim que o programa
// voltar, sem ninguém precisar tocar em nada.
// ---------------------------------------------------------------------------
(function () {
    var tentando = false;

    function voltarQuandoDer() {
        if (tentando) return;
        tentando = true;

        (function perguntar() {
            fetch('/app/vivo', { cache: 'no-store' })
                .then(function (r) {
                    if (r.ok || r.status === 204) location.reload();
                    else setTimeout(perguntar, 4000);
                })
                .catch(function () { setTimeout(perguntar, 4000); });
        })();
    }

    // O Blazor sinaliza pelo próprio modal de reconexão: "failed" = desistiu de
    // tentar, "rejected" = o servidor não reconhece mais o circuito. Nos dois
    // casos recarregar é o caminho, e é a página que sabe disso primeiro.
    function observar(modal) {
        var ver = function () {
            var c = modal.className || '';
            if (c.indexOf('components-reconnect-failed') >= 0 ||
                c.indexOf('components-reconnect-rejected') >= 0) voltarQuandoDer();
        };
        new MutationObserver(ver).observe(modal, { attributes: true, attributeFilter: ['class'] });
        ver();
    }

    var modal = document.getElementById('components-reconnect-modal');
    if (modal) { observar(modal); return; }

    // O modal só entra no DOM na primeira queda de conexão: espera por ele.
    var raiz = new MutationObserver(function () {
        var m = document.getElementById('components-reconnect-modal');
        if (!m) return;
        raiz.disconnect();
        observar(m);
    });
    raiz.observe(document.body, { childList: true, subtree: true });
})();

// Performance Comercial: nas listas de mercado e produto (lado a lado), deixa visíveis
// só as primeiras n linhas; o resto fica na barra de rolagem da própria lista.
window.vpLinhas = (n) => {
    document.querySelectorAll('.cvx-embed .cvx-lado-a-lado .cvx-ibar, .cvx-embed #vendedores .cvx-ibar').forEach(el => {
        const itens = el.querySelectorAll('.ibar-item');
        if (itens.length > n) {
            const a = itens[0].getBoundingClientRect().top, b = itens[n].getBoundingClientRect().top;
            el.style.maxHeight = Math.ceil(b - a) + 'px';
        } else el.style.maxHeight = 'none';
    });
};


// Performance Comercial: um quadro na tela inteira (API de tela cheia; se o navegador
// não deixar, o quadro cobre a janela). O mesmo botão, ou Esc, volta ao normal.
window.vpTelaCheia = function (id) {
    const el = document.getElementById(id);
    if (!el) return;
    const sairJanela = () => { el.classList.remove('tela-cheia'); document.body.classList.remove('vp-tela-cheia'); };
    if (document.fullscreenElement) { document.exitFullscreen(); return; }
    if (el.classList.contains('tela-cheia')) { sairJanela(); return; }
    const cobrir = () => { el.classList.add('tela-cheia'); document.body.classList.add('vp-tela-cheia'); };
    if (el.requestFullscreen) el.requestFullscreen().catch(cobrir); else cobrir();
};
document.addEventListener('keydown', e => {
    if (e.key === 'Escape') document.querySelectorAll('.tela-cheia').forEach(x => { x.classList.remove('tela-cheia'); document.body.classList.remove('vp-tela-cheia'); });
});

// Performance Comercial, "Vendas e propostas, mês a mês": depois de cada render,
// (1) desenha a linha de cada ano nas faixas de valor enviado e de conversão, ligando
// os pontos pela posição real deles na tela; (2) sobe os rótulos que se encostariam,
// para nenhum número ficar por cima de outro.
window.vpmAjustar = function () {
    // os dois quadros: "mes-a-mes" (vendas da empresa toda) e "mes-a-mes-setor" (vendas NB e AFM)
    document.querySelectorAll('.vpm').forEach(raiz => vpmAjustarQuadro(raiz));
};
function vpmAjustarQuadro(raiz) {
    raiz.querySelectorAll('.vpm-banda').forEach(b => {
        const svg = b.querySelector('svg.vpm-banda-svg');
        if (!svg) return;
        const br = b.getBoundingClientRect();
        if (!br.width) return;
        svg.setAttribute('viewBox', `0 0 ${br.width.toFixed(1)} ${br.height.toFixed(1)}`);
        const grupos = new Map();
        b.querySelectorAll('.vpm-pt').forEach(p => {
            const a = p.dataset.ano;
            if (!grupos.has(a)) grupos.set(a, []);
            grupos.get(a).push(p);
        });
        // conversão por quantidade: tracejada; por valor (quadro por setor): pontilhada
        const tracejada = b.classList.contains('valor') ? ' stroke-dasharray="1.5 3"' : b.classList.contains('conv') ? ' stroke-dasharray="5 3"' : '';
        let html = '';
        grupos.forEach(pts => {
            const cor = pts[0].dataset.cor, larg = pts[0].dataset.pri ? 1.7 : 1.3;
            let seg = [], ant = null;
            const fecha = () => {
                if (seg.length > 1) html += `<polyline points="${seg.join(' ')}" fill="none" stroke="${cor}" stroke-width="${larg}"${tracejada} stroke-linejoin="round" stroke-linecap="round" opacity="${pts[0].dataset.pri ? 1 : .8}"/>`;
                seg = [];
            };
            pts.forEach(p => {
                const m = +p.dataset.m;
                if (ant !== null && m !== ant + 1) fecha();
                const r = p.getBoundingClientRect();
                seg.push(`${(r.left + r.width / 2 - br.left).toFixed(1)},${(r.top + r.height / 2 - br.top).toFixed(1)}`);
                ant = m;
            });
            fecha();
        });
        svg.innerHTML = html;
    });
    raiz.querySelectorAll('.vpm-dc').forEach(c => {
        const rot = [...c.querySelectorAll('.vpm-rot:not(.neg)')];
        rot.forEach(l => l.style.setProperty('--dy', '0px'));
        const itens = rot.map(l => ({ l, r: l.getBoundingClientRect() })).filter(x => x.r.width > 0)
            .sort((x, y) => (y.r.bottom - x.r.bottom) || (x.r.left - y.r.left));
        const postos = [];
        itens.forEach(it => {
            let r = { left: it.r.left, right: it.r.right, top: it.r.top, bottom: it.r.bottom }, dy = 0;
            for (let k = 0; k < 10; k++) {
                const h = postos.find(p => r.left < p.right + 2 && p.left < r.right + 2 && r.top < p.bottom && p.top < r.bottom);
                if (!h) break;
                const d = r.bottom - h.top + 1;
                dy += d; r = { left: r.left, right: r.right, top: r.top - d, bottom: r.bottom - d };
            }
            if (dy) it.l.style.setProperty('--dy', dy.toFixed(1) + 'px');
            postos.push(r);
        });
    });
}
(function () {
    let t;
    const de = () => { clearTimeout(t); t = setTimeout(() => window.vpmAjustar && window.vpmAjustar(), 120); };
    window.addEventListener('resize', de);
    document.addEventListener('fullscreenchange', de);
})();

// Resumo Executivo: imprime só o relatório montado (.rx-print), em paisagem; "Salvar como PDF" no navegador.
// Devolve uma promessa que só termina depois da impressão: a página mantém o relatório montado até lá.
window.rxImprimir = function () {
    return new Promise(resolve => {
        document.body.classList.add('rx-imprimindo');
        let st = document.getElementById('rx-pagina');
        if (!st) { st = document.createElement('style'); st.id = 'rx-pagina'; document.head.appendChild(st); }
        st.textContent = '@page { size: A4 landscape; margin: 10mm; }';
        setTimeout(() => {
            try { window.print(); } finally { window.rxFimImpressao(); resolve(); }
        }, 200);
    });
};
window.rxFimImpressao = function () {
    document.body.classList.remove('rx-imprimindo');
    const st = document.getElementById('rx-pagina');
    if (st) st.remove();
};

// Download de arquivo grande gerado no servidor (ex.: a Apresentação Executiva .pptx):
// chega como stream (sem passar por base64 na conexão) e vira um Blob local.
window.appDownloadStream = async (fileName, mime, streamRef) => {
    const buf = await streamRef.arrayBuffer();
    const url = URL.createObjectURL(new Blob([buf], { type: mime }));
    const a = document.createElement('a');
    a.href = url;
    a.download = fileName;
    document.body.appendChild(a);
    a.click();
    a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 15000);
};

// PDF da Apresentação Executiva: imprime a pré-visualização, um slide 16:9 por página.
// O título da aba vira o nome sugerido do arquivo em "Salvar como PDF".
window.axImprimir = function (titulo) {
    return new Promise(resolve => {
        const tituloAntes = document.title;
        if (titulo) document.title = titulo;
        document.body.classList.add('ax-imprimindo');
        let st = document.getElementById('ax-pagina');
        if (!st) { st = document.createElement('style'); st.id = 'ax-pagina'; document.head.appendChild(st); }
        st.textContent = '@page { size: 13.333in 7.5in; margin: 0; }';
        setTimeout(() => {
            try { window.print(); }
            finally {
                document.body.classList.remove('ax-imprimindo');
                st.remove();
                document.title = tituloAntes;
                resolve();
            }
        }, 250);
    });
};

// Performance Comercial: PDF de um quadro (ex.: "Vendas e propostas, mês a mês"), como está na tela.
// O quadro mantém a largura (e o layout) da tela e é reduzido para caber numa folha A4 deitada; no modo
// "Todos os anos" (12 meses) ele ocupa a largura da folha e quebra entre os meses, nunca no meio de um.
// O resto da página some só durante a impressão.
window.vpPdfPreparar = function (id) {
    const alvo = document.getElementById(id);
    if (!alvo) return null;
    if (document.fullscreenElement) { try { document.exitFullscreen(); } catch (e) { } }
    alvo.classList.remove('tela-cheia'); document.body.classList.remove('vp-tela-cheia');
    const r = alvo.getBoundingClientRect();
    const larguraFolha = 1060, alturaFolha = 720;          // A4 deitada, margens de 8 mm (px a 96 dpi)
    const varios = !!alvo.querySelector('.vpm-sm-grid');
    // nos 12 meses, um pouco menor que a largura da folha: as linhas de totais não sobram sozinhas numa página
    const escala = varios ? Math.min(1, larguraFolha / r.width) * 0.93 : Math.min(1, larguraFolha / r.width, alturaFolha / r.height);
    alvo.style.width = r.width + 'px';
    alvo.style.setProperty('--vp-pdf-zoom', escala.toFixed(4));
    const ocultos = [];
    for (let el = alvo; el && el !== document.body; el = el.parentElement)
        for (const irmao of el.parentElement ? el.parentElement.children : [])
            if (irmao !== el && !irmao.classList.contains('vp-pdf-oculto')) { irmao.classList.add('vp-pdf-oculto'); ocultos.push(irmao); }
    document.body.classList.add('vp-pdf');
    alvo.classList.add('vp-pdf-alvo');
    let st = document.getElementById('vp-pdf-pagina');
    if (!st) { st = document.createElement('style'); st.id = 'vp-pdf-pagina'; document.head.appendChild(st); }
    st.textContent = '@page { size: A4 landscape; margin: 8mm; }';
    return () => {
        document.body.classList.remove('vp-pdf');
        alvo.classList.remove('vp-pdf-alvo');
        alvo.style.width = ''; alvo.style.removeProperty('--vp-pdf-zoom');
        ocultos.forEach(x => x.classList.remove('vp-pdf-oculto'));
        st.remove();
        setTimeout(() => window.vpmAjustar && window.vpmAjustar(), 50);
    };
};
window.vpPdf = function (id, titulo) {
    const tituloAntes = document.title;
    const fim = window.vpPdfPreparar(id);
    if (!fim) return;
    if (titulo) document.title = titulo + ' - ' + new Date().toLocaleDateString('pt-BR').replace(/\//g, '-');
    setTimeout(() => {
        try { window.print(); } finally { fim(); document.title = tituloAntes; }
    }, 200);
};

// Performance Comercial, quadro "Vendas por setor": PDF com três páginas (NB + AFM, só NB, só AFM).
// A página passa o filtro de Setor por cada caso e, depois de cada desenho, copia o quadro como está
// na tela para um contêiner fora da vista; no fim, imprime só as cópias, uma por folha A4 deitada.
window.vpPdfMulti = {
    inicio() {
        document.getElementById('vp-pdf-multi')?.remove();
        const c = document.createElement('div');
        c.id = 'vp-pdf-multi';
        document.body.appendChild(c);
    },
    copiar(id, rotulo) {
        const alvo = document.getElementById(id), c = document.getElementById('vp-pdf-multi');
        if (!alvo || !c) return;
        window.vpmAjustar && window.vpmAjustar();
        const r = alvo.getBoundingClientRect();
        const varios = !!alvo.querySelector('.vpm-sm-grid');
        const escala = varios ? Math.min(1, 1060 / r.width) * 0.93 : Math.min(1, 1060 / r.width, 690 / (r.height + 34));
        const pg = document.createElement('section');
        pg.className = 'vp-pdf-pg';
        pg.style.setProperty('--vp-pdf-zoom', escala.toFixed(4));
        const cab = document.createElement('div');
        cab.className = 'vp-pdf-pg-tit';
        cab.textContent = rotulo;
        const copia = alvo.cloneNode(true);
        copia.removeAttribute('id');
        copia.classList.remove('tela-cheia');
        copia.style.width = r.width + 'px';
        pg.append(cab, copia);
        c.appendChild(pg);
    },
    imprimir(titulo) {
        const c = document.getElementById('vp-pdf-multi');
        if (!c || !c.children.length) return;
        const tituloAntes = document.title;
        if (titulo) document.title = titulo + ' - ' + new Date().toLocaleDateString('pt-BR').replace(/\//g, '-');
        let st = document.getElementById('vp-pdf-pagina');
        if (!st) { st = document.createElement('style'); st.id = 'vp-pdf-pagina'; document.head.appendChild(st); }
        st.textContent = '@page { size: A4 landscape; margin: 8mm; }';
        document.body.classList.add('vp-pdf-multi');
        setTimeout(() => {
            try { window.print(); }
            finally {
                document.body.classList.remove('vp-pdf-multi');
                document.title = tituloAntes;
                st.remove(); c.remove();
            }
        }, 200);
    },
    cancelar() { document.getElementById('vp-pdf-multi')?.remove(); },
};

// ---------------------------------------------------------------------------
// Largura das colunas (arrastar a borda direita do cabeçalho).
//
// O puxador (.col-rsz) é escrito pelo Razor dentro de cada <th>; aqui só se
// escuta o arraste (delegação no documento) e se grava a largura no
// localStorage do navegador, por tabela-chave e coluna (data-key / data-rk).
// apply() reaplica as larguras depois de cada render, porque o Blazor não
// mexe no style do <th>. O cabeçalho é arrastável (ordem das colunas): o
// puxador desliga isso enquanto a pessoa ajusta a largura.
// ---------------------------------------------------------------------------
window.colResize = (function () {
    const ler = (chave) => { try { return JSON.parse(localStorage.getItem('colw:' + chave) || '{}'); } catch { return {}; } };
    const gravar = (chave, obj) => { try { localStorage.setItem('colw:' + chave, JSON.stringify(obj)); } catch { } };
    const idCol = (th) => th.getAttribute('data-key') || th.getAttribute('data-rk') || '';
    const fixar = (th, px) => { th.style.width = px + 'px'; th.style.minWidth = px + 'px'; th.style.maxWidth = px + 'px'; };
    // "Automática" = a largura mínima estimada pelo servidor (data-minw), quando houver.
    const auto = (th) => { th.style.width = th.style.maxWidth = ''; th.style.minWidth = th.getAttribute('data-minw') ? th.getAttribute('data-minw') + 'px' : ''; };
    let ativo = null;

    document.addEventListener('mousedown', (e) => {
        const h = e.target.closest && e.target.closest('.col-rsz');
        if (!h) return;
        const th = h.closest('th'), tabela = h.closest('table');
        if (!th || !tabela) return;
        e.preventDefault(); e.stopPropagation();
        ativo = { th, tabela, x: e.clientX, w: th.getBoundingClientRect().width, drag: th.draggable };
        th.draggable = false;
        tabela.classList.add('rsz-on');
        document.body.style.cursor = 'col-resize';
    }, true);
    document.addEventListener('mousemove', (e) => {
        if (!ativo) return;
        fixar(ativo.th, Math.max(48, Math.round(ativo.w + e.clientX - ativo.x)));
    });
    document.addEventListener('mouseup', () => {
        if (!ativo) return;
        const { th, tabela, drag } = ativo;
        ativo = null;
        th.draggable = drag;
        document.body.style.cursor = '';
        const chave = tabela.getAttribute('data-rsz');
        if (chave) { const m = ler(chave); m[idCol(th)] = Math.round(th.getBoundingClientRect().width); gravar(chave, m); }
        // o clique que segue o arraste não deve ordenar a coluna
        setTimeout(() => tabela.classList.remove('rsz-on'), 0);
    });
    document.addEventListener('click', (e) => {
        if (e.target.closest && e.target.closest('.col-rsz')) { e.preventDefault(); e.stopPropagation(); }
    }, true);
    document.addEventListener('dblclick', (e) => {
        const h = e.target.closest && e.target.closest('.col-rsz');
        if (!h) return;
        // duplo clique no puxador: volta a coluna à largura automática
        const th = h.closest('th'), tabela = h.closest('table');
        auto(th);
        const chave = tabela && tabela.getAttribute('data-rsz');
        if (chave) { const m = ler(chave); delete m[idCol(th)]; gravar(chave, m); }
        e.stopPropagation();
    }, true);

    return {
        /** Reaplica as larguras guardadas em todas as tabelas com data-rsz. */
        apply: function () {
            document.querySelectorAll('table[data-rsz]').forEach(t => {
                const m = ler(t.getAttribute('data-rsz'));
                t.querySelectorAll('thead th').forEach(th => { const px = m[idCol(th)]; if (px) fixar(th, px); else if (!th.style.width) auto(th); });
            });
        },
        /** Esquece as larguras de uma chave (todas as colunas voltam ao automático). */
        reset: function (chave) {
            try { localStorage.removeItem('colw:' + chave); } catch { }
            document.querySelectorAll('table[data-rsz="' + chave + '"] thead th').forEach(auto);
        }
    };
})();


// ---------------------------------------------------------------------------
// Triagem das atrasadas (guia Aplicação): arrastar cartões entre as colunas.
// O Blazor cuida de mover (ondragstart/ondrop); aqui só o que ele não faz:
// preencher o dataTransfer (sem isso o Firefox não começa o arraste), aceitar
// o arraste sobre a coluna e acender a coluna de destino.
// ---------------------------------------------------------------------------
(function () {
    let origem = null;   // coluna de onde o cartão saiu: não acende como destino
    function limpar() {
        origem = null;
        document.body.classList.remove('tri-arrastando');
        document.querySelectorAll('.tri-ghost').forEach(x => x.classList.remove('tri-ghost'));
        document.querySelectorAll('.tri-over').forEach(x => x.classList.remove('tri-over'));
    }
    document.addEventListener('dragstart', e => {
        const c = e.target && e.target.closest ? e.target.closest('[data-tri-card]') : null;
        if (!c) return;
        try { e.dataTransfer.setData('text/plain', c.getAttribute('data-tri-card') || ''); e.dataTransfer.effectAllowed = 'move'; } catch (_) { }
        origem = c.closest('[data-tri-zone]');
        c.classList.add('tri-ghost');
        document.body.classList.add('tri-arrastando');
    });
    document.addEventListener('dragover', e => {
        if (!document.body.classList.contains('tri-arrastando')) return;
        const z = e.target && e.target.closest ? e.target.closest('[data-tri-zone]') : null;
        document.querySelectorAll('[data-tri-zone].tri-over').forEach(x => { if (x !== z) x.classList.remove('tri-over'); });
        if (!z) return;
        e.preventDefault();
        e.dataTransfer.dropEffect = 'move';
        if (z !== origem) z.classList.add('tri-over');
    });
    document.addEventListener('drop', limpar);
    document.addEventListener('dragend', limpar);
})();


// ---------------------------------------------------------------------------
// Tabelas com linhas desenhadas aos poucos (Virtualize): no layout automático,
// a largura de cada coluna depende das linhas que estão na tela, e ela mudaria
// a cada rolagem. Aqui a largura já vista vira a mínima da coluna (por chave
// do cabeçalho), então a coluna só cresce, nunca encolhe enquanto se rola.
// ---------------------------------------------------------------------------
window.appTravaLarguras = function (wrapId) {
    const w = document.getElementById(wrapId);
    if (!w) return;
    function travar() {
        const t = w.querySelector('table');
        if (!t) return;
        const m = t.__lw || (t.__lw = {});
        t.querySelectorAll('thead th').forEach((th, i) => {
            const k = th.getAttribute('data-key') || ('#' + i);
            if (th.style.width) return;                      // largura escolhida pela pessoa
            const atual = th.getBoundingClientRect().width;
            if (atual > (m[k] || 0)) m[k] = Math.ceil(atual);
            th.style.minWidth = m[k] + 'px';
        });
    }
    travar();
    // As linhas novas chegam com a rolagem (sem passar pelo componente pai).
    if (!w.__lwScroll) {
        let pend = false;
        w.__lwScroll = true;
        w.addEventListener('scroll', () => {
            if (pend) return;
            pend = true;
            setTimeout(() => { pend = false; travar(); }, 200);
        }, { passive: true });
    }
};
