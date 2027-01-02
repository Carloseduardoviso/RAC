'use strict';
/* Passive, standalone fictional timeline; intentionally no link to seats,
   renderer events, sessions, APIs, or the actual organization. */
(function(root){
  const cutoff='2027-01-02T01:30:00.000Z';
  const declaration=(id,actor,sequence,kind,occurredUtc,taskId=null,recipient=null)=>Object.freeze({
    id:'fixture-event-'+id,actor:'fixture-member-'+actor,sequence,kind,occurredUtc,taskId,recipient
  });
  const sample=Object.freeze({
    schema:'RAC_SYNTHETIC_OFFICE_ACTIVITY_FIXTURE_V1',scope:'SYNTHETIC_ONLY',asOf:cutoff,
    memberIds:Object.freeze(['fixture-member-alpha','fixture-member-beta','fixture-member-gamma']),
    events:Object.freeze([
      declaration('one','alpha',1,'TASK_STARTED','2027-01-02T01:29:28.000Z','fixture-task-one'),
      declaration('two','alpha',2,'TASK_COMPLETED','2027-01-02T01:29:35.000Z','fixture-task-one'),
      declaration('three','alpha',3,'INTERACTION_DECLARED','2027-01-02T01:29:40.000Z',null,'fixture-member-beta'),
      declaration('four','beta',1,'TASK_STARTED','2027-01-02T01:25:00.000Z','fixture-task-two')
    ])
  });
  const observations=Object.freeze({UNKNOWN:'Sem declaração',RECENT_DECLARATION:'Declaração recente no recorte',
    STALE_DECLARATION:'Declaração antiga no recorte'});
  const element=(tag,value)=>{const n=document.createElement(tag);n.textContent=value;return n;};
  function render(input){
    const status=document.getElementById('office3d-activity-status'),list=document.getElementById('office3d-activity-list');
    if(!status||!list)return;
    list.replaceChildren();
    status.textContent='Linha do tempo fictícia indisponível. Nenhuma evidência operacional.';
    const model=root.RacOffice3dActivityBridge?.buildActivityView(input);
    if(!model||model.status==='UNAVAILABLE')return;
    const cards=model.cards.map(card=>{
      const item=element('li','');
      item.append(element('h3',card.id),element('p',observations[card.observation]));
      if(card.latestDeclaredUtc)item.append(element('p','Última declaração: '+card.latestDeclaredUtc));
      if(card.declarations.length){
        const events=element('ol','');
        for(const e of card.declarations){
          events.append(element('li',e.sequence+'. '+e.label+' | '+e.occurredUtc+
            (e.taskId?' | Tarefa fictícia: '+e.taskId:'')+(e.recipient?' | Destinatário fictício: '+e.recipient:'')+
            ' | '+(e.fresh?'Recente no recorte':'Antiga no recorte')));
        }
        item.append(events);
      }
      return item;
    });
    list.replaceChildren(...cards);
    status.textContent='Declarações fictícias · recorte fixo: '+model.asOf+
      ' · Repetições idênticas descartadas: '+model.duplicateDeclarations+'. Nenhuma evidência operacional.';
  }
  root.RacOffice3dActivityPanel=Object.freeze({render});
  render(sample);
})(window);