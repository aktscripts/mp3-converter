const $ = (id) => document.getElementById(id)
const bridge = window.chrome.webview
const send = (action, value = '') => bridge.postMessage({ action, value })
const icons = {
  folder: 'M3 19h18V7H11L9 4H3z M3 10h18',
  min: 'M5 12h14',
  max: 'M5 5h14v14H5z',
  x: 'M5 5l14 14M5 19L19 5',
  link: 'M10 13a5 5 0 0 0 7 .1l3-3A5 5 0 0 0 13 3l-2 2 M14 11a5 5 0 0 0-7 0l-3 3a5 5 0 0 0 7 7l2-2',
  paste: 'M9 5H5v16h14V5h-4M9 3h6v5H9zM9 12h6M9 16h4',
  download: 'M12 3v12m-5-5 5 5 5-5M4 15v5h16v-5',
  plus: 'M12 4v16M4 12h16',
  levels: 'M3 7h3m4 0h11M3 17h10m4 0h4M6 4h4v6H6zM13 14h4v6h-4z',
  down: 'M6 9l6 6 6-6',
  list: 'M3 5h16M3 11h10M3 17h7M17 10v7a2.5 2.5 0 1 0 0 .1M17 10l4 1',
  clock: 'M3 11a9 9 0 1 1 2 7M3 5v6h5M12 7v5l3 2',
  retry: 'M4 10a8 8 0 1 1 1 7M4 4v6h6',
  Local: 'M9 16V6l11-2v12a3 3 0 1 1 0-.1M9 17a3 3 0 1 1 0-.1M9 10l11-2',
  YouTube: 'M9.5 8.5l6 3.5-6 3.5z M4 5Q1 6 1 12t3 7h16q3-1 3-7t-3-7z',
  Spotify: 'M12 2a10 10 0 1 1-.01 0M6 9q6-2 12 .6M7 12q5-1.5 10 .7M8 15q4-1 8 .7',
}
function icon(name) {
  return (
    '<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="' +
    icons[name] +
    '"/></svg>'
  )
}
document.querySelectorAll('[data-i]').forEach((el) => (el.innerHTML = icon(el.dataset.i)))

function draw() {
  const canvas = $('wave'),
    ctx = canvas.getContext('2d'),
    w = canvas.clientWidth,
    h = canvas.clientHeight
  canvas.width = w * 2
  canvas.height = h * 2
  ctx.scale(2, 2)
  const grad = ctx.createLinearGradient(0, 0, w, 0)
  ;['#c394ff00', '#b67dff44', '#ff68b4', '#ff8f89', '#ffc185', '#ff728e'].forEach((c, i) =>
    grad.addColorStop(i / 5, c),
  )
  ctx.strokeStyle = grad
  const gaussian = (x, m, b) => Math.exp(-(((x - m) / b) ** 2))
  ctx.globalCompositeOperation = 'lighter'
  for (let j = 0; j < 55; j++) {
    const t = j / 54
    ctx.lineWidth = 0.64
    ctx.globalAlpha = 0.19 + Math.abs(t - 0.52) * 0.52
    ctx.beginPath()
    for (let x = 0; x <= w; x += 1) {
      const u = x / w
      const y =
        76 +
        8 * Math.sin(u * 9 + t * 3) +
        34 * gaussian(u, 0.46, 0.15) * Math.sin(u * 17 + 1.6 + t * 2.1) +
        (51 + t * 9) * gaussian(u, 0.78, 0.23) * Math.sin(u * 17.8 - 2.25 + t * 2.5) -
        29 * gaussian(u, 1, 0.12) * Math.sin(u * 17 + t * 3) +
        12 * (t - 0.5)
      ctx.lineTo(x, (y * h) / 158)
    }
    ctx.stroke()
  }
  ctx.fillStyle = grad
  for (let i = 1; i < 190; i++) {
    ctx.globalAlpha = 0.09 + (0.42 * (i % 11)) / 11
    ctx.beginPath()
    ctx.arc(((i * 0.61803) % 1) * w, 6 + ((i * 31.81) % 120), 0.35 + (i % 4) * 0.21, 0, Math.PI * 2)
    ctx.fill()
  }
}
draw()
window.addEventListener('resize', draw)
let data = { queue: [], history: [] },
  historyMode = false,
  timer
function toast(msg) {
  clearTimeout(timer)
  $('toast').textContent = msg
  $('toast').hidden = false
  timer = setTimeout(() => ($('toast').hidden = true), 4300)
}
function dialog(title, body, action, ok) {
  $('title').textContent = title
  $('body').textContent = body
  $('ok').textContent = ok
  $('back').hidden = !action
  const modal = document.querySelector('dialog')
  $('back').onclick = () => modal.close()
  $('ok').onclick = () => {
    modal.close()
    if (action) send(action)
  }
  modal.showModal()
}
function element(tag, parent, cls = '', text = '') {
  const el = document.createElement(tag)
  el.className = cls
  el.textContent = text
  parent.append(el)
  return el
}
function render() {
  const items = historyMode ? data.history : data.queue
  $('queue').setAttribute('aria-pressed', !historyMode)
  $('history').setAttribute('aria-pressed', historyMode)
  $('count').textContent = data.queue.length
  $('empty').hidden = historyMode || items.length > 0
  $('nohist').hidden = !historyMode || items.length > 0
  $('rows').hidden = !items.length
  $('clear').hidden = historyMode ? !items.length : !items.some((x) => x.done || x.error)
  $('clear').textContent = historyMode ? 'Clear history' : 'Clear finished'
  const pending = data.queue.filter((x) => !x.done && !x.error).length
  $('cancel').hidden = historyMode || pending < 2
  $('state').textContent = pending ? pending + ' pending' : 'Ready'
  $('state').parentNode.classList.toggle('busy', !!pending)
  $('rate').value = data.rate
  $('path').textContent = $('path').title = data.folder
  const fragment = document.createDocumentFragment()
  items.forEach((item, index) => {
    const row = element('div', fragment, 'row')
    element('i', row, item.source).innerHTML = icon(item.source)
    const detail = element('div', row, 'details')
    element('strong', detail, '', item.title).title = item.path || item.title
    element('small', detail, '', item.source + '  ·  MP3  ·  ' + item.rate + ' kbps')
    if (item.error) element('p', detail, '', item.error)
    if (item.active) {
      const p = element('progress', detail)
      p.max = 100
      p.value = item.percent
    }
    element(
      'span',
      row,
      item.done ? 'done' : item.error ? 'error' : '',
      historyMode
        ? new Date(item.time).toLocaleString(undefined, { dateStyle: 'medium', timeStyle: 'short' })
        : item.status + (item.active && item.percent > 0 ? '  ' + item.percent + '%' : ''),
    )
    function button(action, name, label) {
      const b = element('button', row)
      b.title = label
      b.innerHTML = icon(name)
      b.dataset.action = action
      b.dataset.value = historyMode ? String(index) : item.id
    }
    if (item.done || historyMode) button(historyMode ? 'historyFile' : 'reveal', 'folder', 'Show in folder')
    if (item.error) button('retry', 'retry', 'Retry')
    if (!historyMode) button('remove', 'x', item.active ? 'Cancel conversion' : 'Remove from queue')
  })
  $('rows').replaceChildren(fragment)
}
document.addEventListener('click', (ev) => {
  const b = ev.target.closest('[data-action]')
  if (b) send(b.dataset.action, b.dataset.value)
})
$('queue').onclick = () => {
  historyMode = false
  render()
}
$('history').onclick = () => {
  historyMode = true
  render()
}
$('clear').onclick = () =>
  historyMode
    ? dialog(
        'Clear history?',
        'This removes the list of saved conversions. Your MP3 files will stay on disk.',
        'erase',
        'Clear history',
      )
    : send('clear')
$('cancel').onclick = () =>
  dialog(
    'Cancel all conversions?',
    'This stops the current conversion and removes all waiting items.',
    'cancelAll',
    'Cancel all',
  )
$('rate').onchange = (ev) => send('rate', ev.target.value)
document.querySelector('form').onsubmit = (ev) => {
  ev.preventDefault()
  send('url', $('url').value.trim())
}
$('url').onpaste = (ev) => {
  ev.preventDefault()
  $('url').setRangeText(
    ev.clipboardData.getData('text/plain').replace(/\s+/g, ' '),
    $('url').selectionStart,
    $('url').selectionEnd,
    'end',
  )
}
document.addEventListener('keydown', (ev) => {
  if (ev.ctrlKey && ev.key.toLowerCase() === 'o') {
    ev.preventDefault()
    send('files')
  }
})
window.ondragover = (ev) => {
  ev.preventDefault()
  $('drop').hidden = false
}
window.ondragleave = (ev) => {
  if (!ev.relatedTarget) $('drop').hidden = true
}
window.ondrop = (ev) => {
  ev.preventDefault()
  $('drop').hidden = true
  const files = Array.from(ev.dataTransfer.files)
  if (files.length) bridge.postMessageWithAdditionalObjects({ action: 'drop' }, files)
  else send('url', ev.dataTransfer.getData('text/plain'))
}
bridge.addEventListener('message', (e) => {
  const m = e.data
  if (m.notice) toast(m.notice)
  if ('paste' in m) {
    if (!m.paste) return toast('The clipboard has no text.')
    $('url').value = m.paste.replace(/\s+/g, ' ').trim()
    $('url').focus()
  }
  if (m.added) {
    if (!m.local) $('url').value = ''
    historyMode = false
  }
  if (m.queue) {
    data = m
    render()
  }
})
send('ready')
