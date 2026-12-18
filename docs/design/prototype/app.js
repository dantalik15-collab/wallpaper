// Static UI study. No media playback, operating system calls or telemetry.
const $ = s => document.querySelector(s)
const $$ = s => [...document.querySelectorAll(s)]
const icon = name => `<svg class="icon" aria-hidden="true"><use href="#${name}"/></svg>`
const icons = text => text.replace(/\[([A-Za-z0-9]+)\]/g, (_, name) => icon(name))
$('#workspace').innerHTML = icons($('#workspace').innerHTML)
const art = (i, cls='') => {
  // Use SVG viewports so images keep their proportions at every size.
  const box = i === 0 ? '321 172 864 494' : `${4+i%4*443.5} ${4+Math.floor(i/4)*295.67} 435 287`
  return `<svg class="art ${cls}" viewBox="${box}" preserveAspectRatio="xMidYMid slice" aria-hidden="true">
     <image href="${i ? 'gallery.png' : '../editor.png'}" width="${i ? 1774 : 1586}" height="${i ? 887 : 992}"/></svg>`
}
function layerArt(index){
  return art(0).replace('321 172 864 494', '69 '+(216+index*59)+' 56 41')
}
const names = ['Лунное озеро','Закат','Токио','Глубина','Тихий лес','Марс','Маяк','Полярная ночь','Осенний храм','На вершине','Галактика','Дюны']
const types = ['Сцена','Видео','Сцена','Видео','Изображение','Сцена','Видео','Видео','Сцена','Изображение','Сцена','Изображение']
const typeIcon = {Сцена:'Sparkles', Видео:'Film', Изображение:'Image'}
const pages = [
  ['library','LayoutGrid','Библиотека'], ['favorites','Heart','Избранное'],
  ['collections','FolderClosed','Коллекции'], ['lists','ListMusic','Плейлисты'],
  ['recent','History','История'], ['editor','SlidersHorizontal','Редактор'],
  ['projects','Layers3','Мои проекты'], ['settings','Settings','Настройки']
]
const favorites = new Set([0,2,7,10])
const recent = [0,2,7]
const applied = [0,7]
let selected = 0, page = 'library', paused = false, muted = true
const control = (label, action, symbol) => `<button title="${label}" aria-label="${label}" data-act="${action}">[${symbol}]</button>`
const toggle = (label, on=true) => `<label class="row option">${label}<input type="checkbox" role="switch" ${on?'checked':''}></label>`
const slider = (label, n, max=100, unit='%') => `<label class="row slider">${label}<input type="range" min="0" max="${max}" value="${n}" style="--level:${n/max*100}%" data-unit="${unit}"><output>${unit==='x'?(n/10).toFixed(1).replace('.',','):n}${unit}</output></label>`
const segment = (labels, index=0, cls='') => `<div class="row segment ${cls}">${labels.map((v,i)=>`<button class="${i===index?'picked':''}">${v}</button>`).join('')}</div>`
const monitor = () => $('#display').selectedIndex
$('nav').innerHTML = pages.map(([k,g,t])=>`<button title="${t}" data-act="${k}">${icon(g)}<span>${t}</span></button>`).join('')
function drawTiles(){
  const query = $('input[type=search]').value.toLowerCase().trim()
  const items = (page==='recent'?recent:names.map((_,i)=>i)).filter(i=>
    names[i].toLowerCase().includes(query) && (page!=='favorites'||favorites.has(i)) &&
    (!$('#filter').selectedIndex || types[i]===$('#filter').value))
  $('#tiles').innerHTML = items.map(i=>`
    <article class="${i===selected?'chosen':''}">
      <button class="tile" data-index="${i}">${art(i)}
        <span class="type" title="${types[i]}">${icon(typeIcon[types[i]])}</span>
        ${i===selected?'<span class="check">'+icon('Check')+'</span>':''}
        <span class="name">${names[i]}</span>
      </button>
      <button class="heart ${favorites.has(i)?'liked':''}" data-like="${i}" aria-label="Избранное · ${names[i]}">${icon('Heart')}</button>
    </article>`).join('') || '<p>Нет подходящих обоев</p>'
}
function properties(){
  const scene = types[selected]==='Сцена'
  $('#properties').innerHTML = icons(`
    <div class="row heading"><h2>${names[selected]}</h2>${control('Закрыть','close','X')}</div>
    <div class="scroll">
      <button class="wide artbutton" data-act="preview" title="Развернуть предпросмотр">${art(selected)}<span>[Maximize]</span></button>
      <div class="row meta">${types[selected]} · 1920 × 1080 <small class="green">Низкая нагрузка</small></div>
      <h3>Изображение</h3>
      ${slider('Яркость',100,125)}${slider('Насыщенность',85,125)}
      ${types[selected]!=='Изображение'?slider('Скорость',10,20,'x'):''}
      ${scene?`<hr><h3>Эффекты</h3>${toggle('Туман')}${toggle('Звёзды')}${toggle('Параллакс',false)}`:''}
      <button class="wide outline" data-act="editor">[Pencil] Открыть в редакторе</button>
    </div>
    <div class="row actions"><button data-act="reset">Сбросить</button><button class="primary" data-act="apply">[Check] Применить</button></div>`)
}
function updateBar(){
  $('#active').textContent=names[applied[monitor()]]
  $('#status').textContent=paused?'Пауза вручную':''
  $('.footer [data-act=pause]').innerHTML=icon(paused?'Play':'Pause')
  $('.footer [data-act=mute]').innerHTML=icon(muted?'VolumeX':'Volume2')
}
function settings(){
  const rule=(title,opts)=>`<label class="row option">${title}<select>${opts.map(v=>'<option>'+v+'</option>').join('')}</select></label>`
  const metrics=[['Процессор','0,4 %'],['Видеокарта','1,8 %'],['Память','84 МБ'],['Видеопамять','126 МБ'],['Частота кадров','30 FPS']]
  $('#settings').innerHTML=icons(`<section class="prefs"><h1>Настройки</h1>
   <div class="row tabs">${['Общие','Производительность','Правила','Мониторы','Звук','Ещё [ChevronDown]'].map((t,i)=>`<button ${i===1?'class="underlined"':'data-act="demo"'}>${t}</button>`).join('')}</div>
   <div class="columns"><div>
    <h2>Профиль качества</h2>
    ${segment(['[Leaf] Эко','[Scale] Баланс','[Star] Качество','[SlidersHorizontal] Свой'],1,'profile')}
    <div class="panel">
      <div class="row option">Частота кадров сцен ${segment(['15','30','60'],1,'fps')}</div>
      ${slider('Масштаб рендера',75)}
      ${toggle('Адаптивное качество')}${toggle('Аппаратное декодирование')}
    </div>
    <h2>Автоматическая пауза</h2>
    <div class="panel">
      ${rule('[Gamepad2] Игра на весь экран',['Выгрузить из памяти','Пауза','Продолжить'])}
      ${rule('[AppWindow] Окно развёрнуто',['Пауза','Выгрузить из памяти','Продолжить'])}
      ${rule('[BatteryMedium] Работа от батареи',['Статичный кадр','Пауза','Продолжить'])}
    </div>
    <button class="link" data-act="demo">Настроить правила приложений [ArrowRight]</button>
   </div>
   <section class="panel stats">
    <div class="row"><h2>Текущая нагрузка</h2><small>Пример</small></div>
    <div class="row current">${art(applied[monitor()])}<div><h3>${names[applied[monitor()]]}</h3><span class="green">${paused?'Пауза вручную':'Работает'}</span></div></div>
    <div class="row meta">Загрузка видеокарты, % <small>60 секунд</small></div>
    <div class="chart">
      <div><small>4</small><small>2</small><small>0</small></div>
      <svg viewBox="0 0 400 130" preserveAspectRatio="none">
       <defs><linearGradient id="fade" x2="0" y2="1"><stop stop-color="#a577ff" stop-opacity=".42"/><stop offset="1" stop-color="#a577ff" stop-opacity=".02"/></linearGradient></defs>
       <path fill="url(#fade)" stroke="#ab8bff" stroke-width="2" d="M-5 89 L18 84 32 91 61 85 77 69 92 76 112 74 133 86 166 81 182 61 195 37 211 48 226 71 243 78 261 78 272 70 284 76 299 81 322 71 335 78 351 60 364 62 382 76 405 71 V140H-5Z"/>
      </svg>
    </div>
    ${metrics.map(([k,v])=>`<div class="row metric">${k}<strong>${v}</strong></div>`).join('')}
    <p class="green">Низкая нагрузка</p>
    <button class="wide outline" data-act="demo">[Activity] Проверить нагрузку</button>
   </section></div></section>`)
}
const layers=['Звёзды','Туман','Свечение','Домик','Отражение','Фон']
function editor(){
  $('#editor').innerHTML=icons(`
    <div class="row editbar">
      <button data-act="library">[ArrowLeft]<span>К библиотеке</span></button>
      <strong>${names[selected]}</strong>
      <div class="row editActions">
        ${control('Отменить','demo','Undo2')}${control('Повторить','demo','Redo2')}
        <button class="outline" data-act="demo">[Upload] Экспорт</button>
        <button class="primary" data-act="demo">[Save] Сохранить</button>
      </div>
    </div>
    <div class="row toolbox">
      ${control('Слои','layers','PanelLeft')}
      ${segment(['[MousePointer2]','[Hand]','[Brush]','[SquareDashed]','[Type]','[Sparkles] Эффекты'],0,'toolset')}
      ${segment(['Простой','Расширенный'],1,'mode')}
      ${control('Свойства','inspector','PanelRight')}
    </div>
    <section class="workarea">
      <aside class="layers">
        <div class="row"><h3>Слои</h3>${control('Добавить слой','demo','Plus')}</div>
        ${layers.map((l,i)=>`<div class="row layer ${i===1?'focused':''}">
          ${control('Видимость слоя','eye','Eye')}<button class="layerName">${layerArt(i)}${l}</button>
        </div>`).join('')}
        <button data-act="demo" class="outline wide">[Plus] Добавить слой</button>
      </aside>
      <div class="canvas">
        <div class="board"><button data-act="preview" title="Открыть предпросмотр">${art(selected)}</button></div>
        <div class="row zoom"><span>По размеру</span>${control('Уменьшить','out','Minus')}<output>100%</output>${control('Увеличить','in','Plus')}
        ${control('Развернуть','preview','Maximize')}<small class="green">30 FPS</small></div>
      </div>
      <aside class="inspector"><h3>Свойства</h3>
        <label class="row option">${layerArt(1)}<strong id="layerTitle">Туман</strong><input type="checkbox" checked></label>
        <label class="row option">Режим<select><option>Экран</option><option>Обычный</option></select></label>
        ${slider('Прозрачность',70)}${slider('Скорость',12,20,'x')}${slider('Плотность',45)}
        <label class="row option">Оттенок<input type="color" value="#c89cfb"></label>
        <hr><h3>Движение</h3>${slider('Направление',15,360,'°')}${toggle('Зациклить')}
      </aside>
    </section>
    <div id="timeline">
      <div class="row playback">
        ${control('К началу','start','SkipBack')}${control('Просмотр','demo','Play')}${control('В конец','end','SkipForward')}${control('Повтор','repeat','Repeat')}
        <output>00:06 / 00:30</output><small>30 кадров/с</small>
      </div>
      <div class="tracks">
        <div class="labels">${layers.slice(0,3).map(v=>`<span>[Eye] ${v}</span>`).join('')}</div>
        <div class="strips">
          <div class="row ruler">${[0,5,10,15,20,25,30].map(v=>`<small>${v} с</small>`).join('')}</div>
          ${[[5,39,94],[7,51,82],[18,39,66]].map(points=>`<div class="track">${points.map(v=>`<i style="left:${v}%"></i>`).join('')}</div>`).join('')}
          <input type="range" aria-label="Время" min="0" max="30" value="6">
        </div>
      </div>
    </div>`)
}
function navigate(key){
  page=key
  for(const el of $$('nav button')) el.classList.toggle('picked',el.dataset.act===page)
  for(const el of $$('main')) el.hidden=true
  if(page==='editor'){
    editor()
    $('#editor').hidden=false
  }else if(page==='settings'){
    settings()
    $('#settings').hidden=false
  }else{
    $('#library').hidden=false
    $('#page').textContent=pages.find(([k])=>k===page)[2]
    drawTiles()
    updateBar()
  }
}
function message(title,text){
  $('#notice').innerHTML=icons(`<div class="row"><h2>${title}</h2>${control('Закрыть','dismiss','X')}</div><p>${text}</p>`)
  $('#notice').showModal()
}
function apply(){
  applied[monitor()]=selected
  recent.splice(0,recent.length,...new Set([selected,...recent]))
  updateBar()
}
function setTime(v){
  const pos=$('.strips input')
  pos.value=v
  pos.parentElement.style.setProperty('--pos',v/30*100+'%')
  $('.playback output').textContent='00:'+String(v).padStart(2,'0')+' / 00:30'
}
function showArt(){
  $('#preview').innerHTML=icons(art(selected)+control('Закрыть','dismiss','X'))
  $('#preview').showModal()
}
const actions={
  close:()=>$('#library').classList.add('closed'),
  drawer:()=>$('#library').classList.toggle('closed'),
  library:()=>navigate('library'),recent:()=>navigate('recent'),favorites:()=>navigate('favorites'),
  editor:()=>navigate('editor'),settings:()=>navigate('settings'),
  reset:properties, apply, preview:showArt,
  pause:()=>{paused=!paused; updateBar()},mute:()=>{muted=!muted; updateBar()},
  dismiss:b=>b.closest('dialog').close(),
  layers:()=>$('.workarea').classList.toggle('toggleLeft'),
  inspector:()=>$('.workarea').classList.toggle('toggleRight'),
  in:()=>zoom(10),out:()=>zoom(-10),
  eye:b=>{b.classList.toggle('off');b.innerHTML=icon(b.classList.contains('off')?'EyeOff':'Eye')},
  start:()=>setTime(0),end:()=>setTime(30),repeat:b=>b.classList.toggle('picked')
}
function zoom(change){
  const out=$('.zoom output')
  out.textContent=Math.max(50,Math.min(200,parseInt(out.textContent)+change))+'%'
  $('.board button').style.transform='scale('+parseInt(out.textContent)/100+')'
}
document.addEventListener('click',e=>{
  const b=e.target.closest('button')
  if(!b)return
  if(b.id==='restore'){
    document.body.classList.toggle('restored')
    return
  }
  if(b.dataset.act){
    const action=actions[b.dataset.act]
    if(action)action(b)
    else message(b.title||b.textContent,'Это макет интерфейса. Здесь можно проверить компоновку библиотеки, производительности и редактора. Действия с файлами и системой отключены.')
  }else if(b.dataset.index!==undefined){
    selected=+b.dataset.index
    $('#library').classList.remove('closed')
    $$('#tiles article').forEach(el=>{
      const active=+el.querySelector('.tile').dataset.index===selected
      el.classList.toggle('chosen',active)
      el.querySelector('.check')?.remove()
      if(active)el.querySelector('.tile').insertAdjacentHTML('beforeend','<span class="check">'+icon('Check')+'</span>')
    })
    properties()
  }else if(b.dataset.like!==undefined){
    const i=+b.dataset.like
    if(favorites.has(i))favorites.delete(i)
    else favorites.add(i)
    drawTiles()
  }else if(b.classList.contains('layerName')){
    $$('.layer').forEach(el=>el.classList.toggle('focused',el===b.parentNode))
    $('#layerTitle').textContent=b.textContent.trim()
    $('.inspector .art').replaceWith(b.querySelector('.art').cloneNode(true))
  }else if(b.closest('.segment')){
    const group=b.closest('.segment')
    for(const child of group.children)child.classList.toggle('picked',child===b)
    const idx=[...group.children].indexOf(b)
    if(group.classList.contains('mode'))$('#editor').classList.toggle('simple',!idx)
    if(group.classList.contains('profile')&&idx<3){
      $$('.fps button')[idx].click()
      const s=$('#settings input[type=range]')
      s.value=[50,75,100][idx]
      s.dispatchEvent(new Event('input',{bubbles:true}))
    }
  }
})
document.addEventListener('dblclick',e=>{if(e.target.closest('.tile'))apply()})
document.addEventListener('keydown',e=>{
  if($('dialog[open]'))return
  if(e.key==='Escape'){
    if(page==='editor')navigate('library')
    else if(!$('#library').hidden)actions.close()
  }
  if(e.code==='Space' && !e.target.matches('input,select,button:not(.tile)') && page!=='settings'){
    e.preventDefault()
    showArt()
  }
})
document.addEventListener('input',e=>{
  const t=e.target
  if(t.matches('.strips input'))setTime(+t.value)
  if(!t.matches('.slider input'))return
  t.style.setProperty('--level',t.value/t.max*100+'%')
  const unit=t.dataset.unit
  t.nextElementSibling.textContent=(unit==='x'?(t.value/10).toFixed(1).replace('.',','):t.value)+unit
  if(t.closest('#properties')){
    const inputs=$$('#properties .slider input')
    $('#properties .art').style.filter=`brightness(${inputs[0].value}%) saturate(${inputs[1].value}%)`
  }
})
$('#display').onchange=updateBar
$('#filter').onchange=drawTiles
$('input[type=search]').oninput=drawTiles
properties()
navigate(['editor','settings'].includes(location.hash.slice(1))?location.hash.slice(1):'library')
