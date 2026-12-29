if(location.protocol==='file:'){
  document.querySelectorAll('a[href]').forEach(a=>{
    const url=new URL(a.href); if(url.protocol==='file:' && url.pathname.endsWith('/')){url.pathname+='index.html';a.href=url.href}
  })
}
const menu=document.querySelector('details')
document.addEventListener('click',e=>{if(!menu.contains(e.target))menu.open=false})
document.addEventListener('keydown',e=>{if(e.key==='Escape')menu.open=false})
for(const [id,cls] of [['move','moved'],['shine','dark']]){
  document.getElementById(id)?.addEventListener('click',e=>{
    document.querySelector('.scene').classList.toggle(cls)
    const b=e.currentTarget
    b.setAttribute('aria-pressed',String(b.getAttribute('aria-pressed')!=='true'))
  })
}
document.querySelectorAll('.copy button').forEach(button=>{
  const label=button.textContent
  button.onclick=async()=>{
    const code=button.previousElementSibling
    try{await navigator.clipboard.writeText(code.textContent)}
    catch{
      const range=document.createRange()
      range.selectNodeContents(code)
      const selection=getSelection()
      selection.removeAllRanges()
      selection.addRange(range)
      if(!document.execCommand('copy'))return
    }
    button.textContent=button.dataset.done
    setTimeout(()=>button.textContent=label,1800)
  }
})
