import {chatCommands,parseChatCommand,compactInstruction,compactMaxTokens,summaryPrefix,type ChatCommand} from '../../api/chatCommands';
import { LibrarySelectors } from './LibrarySelectors';
import { defaultGeneration } from '../../api/library';
import { Icon } from '../Icon';
import { lazy, Suspense, useEffect, useLayoutEffect, useRef, useState } from 'react';
import type { ClipboardEvent, DragEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { InfoPopover } from '../../components/ui/InfoPopover';
import { ApiError } from '../../api/ApiClient';
import { ActionMenu, CopyButton, Modal } from '../../components/ui';
import { formatBytes } from '../../i18n/format';
import type { FileObject } from '../../api/files';
import { useApi } from '../ApiProvider';
import { AttachmentError, MAX_ATTACHMENTS, MAX_AUDIO_BYTES, MAX_IMAGE_BYTES, MAX_TEXT_BYTES, attachmentGate, capabilitiesOf, fileReference, readAttachment } from './attachments';
import type { Attachment, ModelCapabilities } from './attachments';
import { needsContentParts, ollamaRequest, openAIRequest, parseOllamaEvent, parseOpenAIEvent } from './chatProtocol';
import type { ChatTurn, ChatUpdate } from './chatProtocol';

const ChatMarkdown=lazy(()=>import('./ChatMarkdown'));
const IMAGE_ACCEPT='image/png,image/jpeg,image/gif,image/webp,.png,.jpg,.jpeg,.gif,.webp';
const AUDIO_ACCEPT='audio/wav,audio/x-wav,audio/mpeg,audio/flac,.wav,.mp3,.flac';
const TEXT_ACCEPT='text/*,application/json,application/xml,.txt,.md,.markdown,.csv,.tsv,.json,.jsonl,.xml,.yaml,.yml,.toml,.ini,.log,.html,.css,.js,.jsx,.ts,.tsx,.py,.cs,.java,.go,.rs,.rb,.php,.c,.h,.cpp,.hpp,.swift,.kt,.sh,.ps1,.sql';

/** Thumbnails and file chips for a turn's attachments, with optional remove buttons for the composer. */
function AttachmentList({attachments,onRemove}:{attachments:Attachment[];onRemove?:(id:string)=>void}):JSX.Element {
  const {t,i18n}=useTranslation();
  return <ul className="sa-attachment-list" aria-label={t('chat.attachments')}>{attachments.map(item=><li key={item.id} className={`sa-attachment sa-attachment--${item.kind}`}>
    {item.kind==='image' && item.dataUrl ? <img src={item.dataUrl} alt={t('chat.attachmentImage',{name:item.name})}/> : <span className="sa-attachment__icon"><Icon name={item.kind==='audio'?'audio':'file'}/></span>}
    <span className="sa-attachment__text"><span className="sa-attachment__name" title={item.name}>{item.name}</span><small>{item.kind==='file'?t('chat.uploadedFile'):formatBytes(item.size,i18n.language)}</small></span>
    {onRemove && <button type="button" className="sa-btn sa-btn--ghost sa-btn--icon sa-attachment__remove" aria-label={t('chat.removeAttachment',{name:item.name})} onClick={()=>onRemove(item.id)}><Icon name="close"/></button>}
  </li>)}</ul>;
}

/**
 * The collapsible Reasoning card. Its body scrolls inside a bounded box and, while the model is still thinking,
 * follows the newest text unless the reader has scrolled up to read earlier reasoning.
 */
function Reasoning({text,streaming}:{text:string;streaming:boolean}):JSX.Element {
  const {t}=useTranslation();
  const body=useRef<HTMLDivElement>(null);
  const pinned=useRef(true);
  const [open,setOpen]=useState(false);
  useLayoutEffect(()=>{const element=body.current;if(element && open && pinned.current)element.scrollTop=element.scrollHeight;},[text,open]);
  return <details className="sa-chat-reasoning" open={open} onToggle={event=>setOpen((event.currentTarget as HTMLDetailsElement).open)}>
    <summary>{t('chat.reasoning')}{streaming && <span className="sa-chat-reasoning__live" aria-hidden="true"/>}</summary>
    <div ref={body} className="sa-chat-reasoning__text" tabIndex={0} onScroll={event=>{const element=event.currentTarget;pinned.current=element.scrollHeight-element.scrollTop-element.clientHeight<24;}}>{text}</div>
  </details>;
}

type Mode = 'chat' | 'embeddings';
type Message = {role:'user'|'assistant';content:string; metrics?: Metrics; reasoning?: string; attachments?: Attachment[]};
type Metrics = {ttft?:number;elapsed:number;input?:number;output?:number;generation?:number};
/** Conversation playground with per-turn timing, usage, and request-scoped sampling controls. */
export function PlaygroundView(): JSX.Element {
  const { t, i18n } = useTranslation();
  const api = useApi();
  const controller = useRef<AbortController | null>(null);
  const log = useRef<HTMLDivElement>(null);
  const [available, setAvailable] = useState<string[]>([]);
  const [capabilityMap,setCapabilityMap]=useState<Record<string,ModelCapabilities>>({});
  const [attachments,setAttachments]=useState<Attachment[]>([]);
  const [attachError,setAttachError]=useState<string[]>([]);
  const [dragging,setDragging]=useState(false);
  const [pickerOpen,setPickerOpen]=useState(false);
  const [uploaded,setUploaded]=useState<FileObject[]|null>(null);
  const [uploadedError,setUploadedError]=useState<string|null>(null);
  const fileInput=useRef<HTMLInputElement>(null);
  const [model, setModel] = useState('');
  const [modelError, setModelError] = useState(false);
  const [mode, setMode] = useState<Mode>('chat');
  const [prompt, setPrompt] = useState('');
  const [messages, setMessages] = useState<Message[]>([]);
  const [context,setContext]=useState<Message[]>([]);
  const [summary,setSummary]=useState('');
  const [notice,setNotice]=useState('');
  const [vector, setVector] = useState<number[] | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [system, setSystem] = useState('');
  const [configuration,setConfiguration]=useState(defaultGeneration);
  const [libraryReady,setLibraryReady]=useState(false);
  const streaming=configuration.StreamResponse;
  const [quip,setQuip]=useState(0);
  const ownerRef=useRef(api);useLayoutEffect(()=>{ownerRef.current=api;},[api]);
  const [owner,setOwner]=useState(api);
  if(owner!==api){setOwner(api);setAttachments([]);setAttachError([]);setMessages([]);setContext([]);setSummary('');setNotice('');setSystem('');setConfiguration(defaultGeneration());setLibraryReady(false);setBusy(false);setPrompt('');setVector(null);setError(null);}
  useEffect(()=>{if(!busy)return;const interval=window.setInterval(()=>setQuip(current=>(current+1)%6),4000);return ()=>window.clearInterval(interval);},[busy]);
  useEffect(() => {
    let active=true;
    setModelError(false);
    void api.listModels().then((value) => {
      if(!active)return;
      const models = ((value as {models?:{name?:string;model?:string;capabilities?:string[]|{completions?:boolean}}[]}).models ?? [])
        .map(item=>({...item,name:item.name || item.model || ''})).filter(item=>item.name.trim());
      const preferred=models.find(item=>Array.isArray(item.capabilities)?item.capabilities.includes('completion'):item.capabilities?.completions===true) ?? models[0];
      const names=models.map(item=>item.name);
      setCapabilityMap(Object.fromEntries(models.map(item=>[item.name,capabilitiesOf(item.capabilities)])));
      setAvailable(names); setModel(preferred?.name ?? '');
    }).catch(()=>{if(active){setModelError(true);setAvailable([]);setModel('');}});
    return () => {active=false;controller.current?.abort();};
  }, [api]);
  useEffect(()=>{
    const element=log.current;if(!element)return;
    const follow=():void=>{element.scrollTop=element.scrollHeight;};
    follow();
    // Lazy Markdown and wrapped content can change height after the message update commits.
    const observer=new ResizeObserver(follow);
    observer.observe(element);
    if(element.lastElementChild)observer.observe(element.lastElementChild);
    return ()=>observer.disconnect();
  },[messages,notice]);
  const number = (n:number) => new Intl.NumberFormat(i18n.language,{maximumFractionDigits:2}).format(n);
  const capabilities:ModelCapabilities=capabilityMap[model] ?? {vision:false,audio:false};
  const size=(bytes:number):string=>formatBytes(bytes,i18n.language);
  const imageGate=attachmentGate('image',capabilities);
  const audioGate=attachmentGate('audio',capabilities);
  const addFiles=async(files:File[]):Promise<void>=>{
    if(!files.length || mode!=='chat')return;
    const errors:string[]=[];
    const added:Attachment[]=[];
    let room=MAX_ATTACHMENTS-attachments.length;
    for(const file of files){
      if(room<=0){errors.push(t('chat.tooMany',{count:MAX_ATTACHMENTS}));break;}
      try{added.push(await readAttachment(file,capabilities,size));room--;}
      catch(err){errors.push(err instanceof AttachmentError?t(err.key,err.values):t('chat.readFailed',{name:file.name}));}
    }
    if(added.length)setAttachments(current=>[...current,...added].slice(0,MAX_ATTACHMENTS));
    setAttachError(errors);
  };
  const chooseFiles=(accept:string):void=>{const input=fileInput.current;if(!input)return;input.accept=accept;input.value='';input.click();};
  const openPicker=():void=>{
    setPickerOpen(true);setUploaded(null);setUploadedError(null);
    api.listFiles({limit:100,order:'desc'}).then(list=>setUploaded(list.data ?? [])).catch(err=>setUploadedError(err instanceof ApiError ? `${err.status}: ${err.message}` : t('files.loadError')));
  };
  const pickUploaded=(file:FileObject):void=>{
    setPickerOpen(false);
    if(attachments.length>=MAX_ATTACHMENTS){setAttachError([t('chat.tooMany',{count:MAX_ATTACHMENTS})]);return;}
    setAttachments(current=>[...current,fileReference(file.id,file.filename,file.bytes)]);setAttachError([]);
  };
  const onDragOver=(event:DragEvent<HTMLFormElement>):void=>{if(mode!=='chat' || !Array.from(event.dataTransfer.types).includes('Files'))return;event.preventDefault();event.dataTransfer.dropEffect='copy';if(!dragging)setDragging(true);};
  const onDrop=(event:DragEvent<HTMLFormElement>):void=>{setDragging(false);if(mode!=='chat' || !event.dataTransfer.files.length)return;event.preventDefault();void addFiles(Array.from(event.dataTransfer.files));};
  const onPaste=(event:ClipboardEvent<HTMLTextAreaElement>):void=>{if(mode!=='chat' || !event.clipboardData.files.length)return;event.preventDefault();void addFiles(Array.from(event.clipboardData.files));};
  const clearConversation=():void=>{setAttachError([]);setMessages([]);setContext([]);setSummary('');setNotice('');setVector(null);setError(null);};
  const runCommand=async(command:ChatCommand):Promise<void>=>{
    if(busy && command.id!=='stop'){setNotice(t('chatCommands.busy'));return;}
    setPrompt('');
    if(command.arguments && command.id!=='model'){setNotice(t('chatCommands.unknown'));return;}
    if(command.id==='help'){setNotice(chatCommands.map(item=>`${item.usage} — ${t(item.description)}`).join('\n')+'\n'+t('chatCommands.literal'));return;}
    if(command.id==='clear'){clearConversation();setNotice(t('chatCommands.cleared'));return;}
    if(command.id==='stop'){if(busy)controller.current?.abort();else setNotice(t('chatCommands.idle'));return;}
    if(command.id==='status'){setNotice(`${t('playground.model')}: ${model || '—'} · MaxTokens: ${configuration.MaxTokens ?? '—'}\n${t('chatCommands.context')}: ${context.length}${summary?' + '+t('chatCommands.summary'):''}`);return;}
    if(command.id==='model'){
      if(!command.arguments){setNotice('/model [name]\n'+available.join('\n'));return;}
      const selected=available.find(name=>name.toLowerCase()===command.arguments.toLowerCase());
      if(selected){setModel(selected);setNotice(`${t('playground.model')}: ${selected}`);}else setNotice(t('chatCommands.modelUnknown'));
      return;
    }
    if(command.id!=='compact'){setNotice(t('chatCommands.unknown'));return;}
    if(!context.length){setNotice(t('chatCommands.noConversation'));return;}
    if(!model){setNotice(t('chat.selectModel'));return;}
    const requestClient=api;
    const keep=context.length>2?2:0;
    const earlier=context.slice(0,context.length-keep).map(({role,content})=>({role,content}));
    const recent=keep?context.slice(-keep):[];
    controller.current=new AbortController();setBusy(true);setError(null);setNotice(t('chatCommands.compacting'));
    try{
      const result=await api.chat({model,stream:false,messages:[{role:'system',content:compactInstruction},{role:'user',content:JSON.stringify({previousSummary:summary,earlierMessages:earlier})}],options:{temperature:0.2,num_predict:compactMaxTokens,display_thinking:false,stop:[]}},controller.current.signal) as {done?:boolean;cancelled?:boolean;done_reason?:string;message?:{content?:string}};
      if(result.done!==true || result.cancelled || result.done_reason==='length' || !result.message?.content?.trim())throw new Error(t('chatCommands.summaryFailed'));
      if(ownerRef.current!==requestClient || controller.current.signal.aborted)return;
      setSummary(result.message.content);setContext(recent);setNotice(t('chatCommands.compacted'));
    }catch(err){
      if(ownerRef.current===requestClient){setNotice(t('chatCommands.summaryFailed'));if(!(err instanceof DOMException && err.name==='AbortError'))setError(err instanceof Error?err.message:t('chatCommands.summaryFailed'));}
    }finally{if(ownerRef.current===requestClient)setBusy(false);}
  };
  const send = async (): Promise<void> => {
    const command=parseChatCommand(prompt);
    if(mode==='chat' && command.isCommand){await runCommand(command);return;}
    const pending=mode==='chat'?attachments:[];
    if (!model || (!prompt.trim() && !pending.length) || busy || (mode==='chat'&&!libraryReady)) return;
    const refused=pending.map(item=>attachmentGate(item.kind,capabilities,item.referencedKind)).find(gate=>!gate.allowed);
    if(refused){setError(t(refused.reasonKey ?? 'chat.unsupported',{name:''}));return;}
    const requestClient=api;
    controller.current = new AbortController();
    setNotice('');setBusy(true); setQuip(current=>(current+1+Math.floor(Math.random()*5))%6); setError(null); setVector(null);
    const form = document.getElementById('sa-chat-form') as HTMLFormElement | null;
    if (form && !form.reportValidity()) {setBusy(false);return;}
    const input = (mode==='chat'?command.prompt:prompt).trim();
    const userTurn:Message={role:'user',content:input,...(pending.length?{attachments:pending}:{})};
    const conversation:Message[] = [...messages.filter(m=>m.content || m.attachments?.length),userTurn];
    const requestConversation:Message[]=[...context,userTurn];
    const started = performance.now();
    let first: number | undefined;
    let response = '';
    let reasoning = '';
    let stats: Metrics = {elapsed:0};
    let done=false;
    let tokenLimit=false;
    const assistant=(metrics:Metrics):Message=>({role:'assistant',content:response,metrics,...(reasoning?{reasoning}:{})});
    const timer=mode==='chat'?window.setInterval(()=>{if(ownerRef.current===requestClient)setMessages([...conversation,assistant({...stats,elapsed:performance.now()-started})]);},200):undefined;
    if(mode==='chat') {setMessages([...conversation,{role:'assistant',content:'',metrics:stats}]);setPrompt('');setAttachments([]);setAttachError([]);}
    try {
      if (mode === 'chat') {
        const turns:ChatTurn[]=[...(system.trim() ? [{role:'system' as const,content:system}] : []),...(summary?[{role:'system' as const,content:summaryPrefix+summary}]:[]),...requestConversation.map(({role,content,attachments:files})=>({role,content,...(files?.length?{attachments:files}:{})}))];
        // Attachments need OpenAI content parts (image_url, input_audio, file); plain turns keep the Ollama protocol.
        const openAI=needsContentParts(turns);
        const request=openAI?openAIRequest(model,turns,configuration):ollamaRequest(model,turns,configuration);
        const parse:(event:unknown)=>ChatUpdate=openAI?parseOpenAIEvent:parseOllamaEvent;
        const receive = (event:unknown):void => {
          if(ownerRef.current!==requestClient)return;
          const update=parse(event);
          if(update.done) {done=true;tokenLimit=tokenLimit || update.tokenLimit;}
          if(update.error) throw new Error(update.error);
          if(update.content && first===undefined) first=performance.now()-started;
          // Suppress only presentation whitespace before the first visible character; retain internal newlines.
          response=(response+update.content).replace(/^\s*\n+/, '');
          reasoning+=update.reasoning;
          stats={elapsed:performance.now()-started,ttft:update.firstTokenMs ?? (streaming?first:undefined),
            input:update.input ?? stats.input,
            output:update.output ?? stats.output,
            generation:update.generationSeconds ?? stats.generation};
          setMessages([...conversation,assistant({...stats})]);
        };
        if(openAI){
          if(streaming)await api.chatCompletionStream(request,receive,controller.current.signal);
          else receive(await api.chatCompletion(request,controller.current.signal));
        } else {
          if(streaming)await api.chatStream(request,receive,controller.current.signal);
          else receive(await api.chat({...request,stream:false},controller.current.signal));
        }
        if(!done) throw new Error(t('chat.incomplete'));
        if(ownerRef.current===requestClient)setContext([...requestConversation,{role:'assistant',content:response}]);
        if(tokenLimit && ownerRef.current===requestClient) setError(t('chat.tokenLimit'));
      } else {
        const result=await api.embeddings({model,input},controller.current.signal);
        const record=result as {embedding?:number[];embeddings?:number[][]};
        if(ownerRef.current===requestClient)setVector(record.embedding ?? record.embeddings?.[0] ?? null);
      }
    } catch (err) {
      if (ownerRef.current===requestClient && !(err instanceof DOMException && err.name==='AbortError')) setError(err instanceof ApiError ? `${err.status}: ${err.message}` : err instanceof Error ? err.message : t('playground.failed'));
    } finally {
      window.clearInterval(timer);
      if(ownerRef.current===requestClient){
        if(mode==='chat') setMessages([...conversation,assistant({...stats,elapsed:performance.now()-started})]);
        setBusy(false);
      }
    }
  };
  return <div className="sa-playground-page">
    <div className="sa-page__toolbar sa-playground-toolbar"><h1 className="sa-page__title" title={t('text.tryAPromptStreamAResponseOr')}>{t('playground.title')}</h1>
      <div className="sa-chat-tabs">{(['chat','embeddings'] as Mode[]).map(item=><button key={item} className={`sa-btn ${mode===item?'sa-btn--primary':''}`} disabled={busy} aria-pressed={mode===item} onClick={()=>setMode(item)}>{t(`playground.${item}`)}</button>)}<button className="sa-btn" disabled={busy || !messages.length} onClick={clearConversation}>{t('chat.clear')}</button></div>
    </div>
    <div className="sa-chat-layout">
      <section className="sa-chat-panel">
        <header className="sa-chat-header"><label className="sa-filterbar__field sa-chat-model"><span className="sa-filterbar__label">{t('playground.model')}</span><select aria-label={t('playground.model')} disabled={busy} value={model} onChange={e=>{const next=e.target.value;const nextCapabilities=capabilityMap[next] ?? {vision:false,audio:false};setModel(next);clearConversation();setAttachments(current=>current.filter(item=>attachmentGate(item.kind,nextCapabilities,item.referencedKind).allowed));}}><option value="" disabled>{t('chat.selectModel')}</option>{available.map(name=><option key={name} value={name}>{name}</option>)}</select></label>{mode==='chat'&&<LibrarySelectors busy={busy} onPromptChange={setSystem} onConfigurationChange={setConfiguration} onReady={setLibraryReady}/>}</header>
        {modelError && <p role="alert" className="sa-error">{t('models.loadError')}</p>}
        {!modelError && !available.length && <p className="sa-settings-note">{t('chat.noModels')}</p>}
        <div ref={log} tabIndex={0} className="sa-chat-messages" role="log" aria-label={t('chat.conversation')}>
          {mode==='chat' && !messages.length && <div className="sa-chat-empty"><img src="/images/sharp-logo.png" alt="SharpAI"/><h2>{t('chat.start')}</h2><p>{t('chat.startHelp')}</p></div>}
          {mode==='chat' && messages.map((message,index)=><div key={index} className={`sa-chat-turn sa-chat-turn--${message.role}`}><article className={`sa-chat-message sa-chat-message--${message.role}`}><header><strong>{t(message.role==='user'?'chat.you':'playground.response')}</strong>{message.content && <CopyButton value={message.content}/>}</header>{message.reasoning && <Reasoning text={message.reasoning} streaming={busy && index===messages.length-1}/>}<div className="sa-chat-content">{message.role==='assistant' && message.content ? <Suspense fallback={message.content}><ChatMarkdown text={message.content}/></Suspense> : message.content || (busy&&index===messages.length-1?'':message.attachments?.length?'':'—')}</div>{message.attachments?.length ? <AttachmentList attachments={message.attachments}/> : null}
            {message.metrics && message.content && <InfoPopover label={t('chat.telemetry')}><strong className="sa-metrics-title">{t('chat.telemetry')}</strong><dl className="sa-chat-metrics">{[
  {label:'chat.ttft',value:message.metrics.ttft===undefined?'—':`${number(message.metrics.ttft/1000)} s`},
  {label:'chat.totalTime',value:`${number(message.metrics.elapsed/1000)} s`},
  {label:'chat.streaming',value:message.metrics.ttft===undefined?'—':`${number(Math.max(0,message.metrics.elapsed-message.metrics.ttft)/1000)} s`},
  {label:'chat.inputTokens',value:message.metrics.input===undefined?'—':number(message.metrics.input)},
  {label:'chat.outputTokens',value:message.metrics.output===undefined?'—':number(message.metrics.output)},
  {label:'chat.totalTokens',value:message.metrics.input===undefined || message.metrics.output===undefined?'—':number(message.metrics.input+message.metrics.output)},
  {label:'chat.speed',value:message.metrics.generation && message.metrics.output!==undefined?number(message.metrics.output/message.metrics.generation):'—'},
].map(({label,value})=><div key={label}><dt>{t(label)}</dt><dd>{value}</dd></div>)}</dl></InfoPopover>}
          </article>{busy&&index===messages.length-1&&message.role==='assistant'&&!message.content&&<p className="sa-chat-quip" role="status"><em>{t(`quips.${quip}`)}</em></p>}</div>)}
          {mode==='embeddings' && vector && <article className="sa-chat-message"><strong>{t('playground.dimensions')}: {number(vector.length)} — {t('playground.preview')}</strong><pre>{`[${vector.slice(0,12).map(n=>n.toFixed(4)).join(', ')}${vector.length>12?', …':''}]`}</pre></article>}
          {mode==='chat' && notice && <div className="sa-chat-command-notice" role="status"><pre>{notice}</pre></div>}
        </div>
        {error && <p role="alert" className="sa-error">{error}</p>}
        <form id="sa-chat-form" className={`sa-chat-composer ${mode==='chat'?'sa-chat-composer--attachments':''} ${dragging?'sa-chat-composer--dragging':''}`} onSubmit={e=>{e.preventDefault();void send();}} onDragOver={onDragOver} onDragLeave={event=>{if(!event.currentTarget.contains(event.relatedTarget as Node | null))setDragging(false);}} onDrop={onDrop}>
          {mode==='chat' && attachments.length>0 && <div className="sa-chat-composer__attachments"><AttachmentList attachments={attachments} onRemove={id=>setAttachments(current=>current.filter(item=>item.id!==id))}/></div>}
          {mode==='chat' && attachError.length>0 && <p role="alert" className="sa-error sa-chat-composer__attach-error">{attachError.join(' ')}</p>}
          {mode==='chat' && <div className="sa-chat-attach"><ActionMenu icon="paperclip" placement="above" label={t('chat.attach')} disabled={busy} items={[
            {label:t('chat.attachImage'),disabled:!imageGate.allowed,help:imageGate.allowed?t('chat.imageHelp',{limit:size(MAX_IMAGE_BYTES)}):t(imageGate.reasonKey ?? ''),detail:imageGate.allowed?undefined:t(imageGate.reasonKey ?? ''),onClick:()=>chooseFiles(IMAGE_ACCEPT)},
            {label:t('chat.attachAudio'),disabled:!audioGate.allowed,help:audioGate.allowed?t('chat.audioHelp',{limit:size(MAX_AUDIO_BYTES)}):t(audioGate.reasonKey ?? ''),detail:audioGate.allowed?undefined:t(audioGate.reasonKey ?? ''),onClick:()=>chooseFiles(AUDIO_ACCEPT)},
            {label:t('chat.attachText'),help:t('chat.textHelp',{limit:size(MAX_TEXT_BYTES)}),onClick:()=>chooseFiles(TEXT_ACCEPT)},
            {label:t('chat.attachUploaded'),help:t('chat.uploadedHelp'),onClick:openPicker},
          ]}/><input ref={fileInput} type="file" multiple hidden aria-label={t('chat.attach')} onChange={event=>{const files=Array.from(event.target.files ?? []);event.target.value='';void addFiles(files);}}/></div>}
          <label className="sa-filterbar__field" data-help={mode==='embeddings'?'embeddingText':undefined}><textarea rows={1} aria-label={t(mode==='chat'?'playground.prompt':'playground.input')} disabled={busy && mode!=='chat'} value={prompt} onChange={e=>setPrompt(e.target.value)} onPaste={onPaste} placeholder={t('chat.promptHelp')+(mode==='chat'?' /?':'')} onKeyDown={e=>{if(!e.shiftKey && e.key==='Enter'){e.preventDefault();void send();}}}/></label>{busy?<button type="button" className="sa-btn sa-btn--icon sa-chat-stop" aria-label={t('text.stopGenerating')} onClick={()=>controller.current?.abort()}><Icon name="stop"/></button>:<button className="sa-btn sa-btn--primary" disabled={(!prompt.trim() && !(mode==='chat' && attachments.length)) || (!(mode==='chat'&&parseChatCommand(prompt).isCommand) && (!model || (mode==='chat'&&!libraryReady)))}>{t(mode==='chat'?'playground.send':'playground.embed')}</button>}<small className="sa-chat-warning">{t('chat.warning')}{mode==='chat' && <> · /?</>}</small>
          {dragging && <div className="sa-chat-drop" aria-hidden="true">{t('chat.dropHint')}</div>}
        </form>
      </section>

    </div>
    <Modal open={pickerOpen} title={t('chat.pickTitle')} onClose={()=>setPickerOpen(false)}>
      {uploadedError ? <p role="alert" className="sa-error">{uploadedError}</p> : uploaded===null ? <p>{t('common.loading')}</p> : uploaded.length===0 ? <p className="sa-heading-description">{t('chat.pickEmpty')}</p> :
        <ul className="sa-file-picker">{uploaded.map(file=>{const reference=fileReference(file.id,file.filename,file.bytes);const gate=attachmentGate('file',capabilities,reference.referencedKind);return <li key={file.id}>
          <button type="button" className="sa-file-picker__item" disabled={!gate.allowed} title={gate.allowed?t('chat.pickFile',{name:file.filename}):t(gate.reasonKey ?? '')} aria-label={t('chat.pickFile',{name:file.filename})} onClick={()=>pickUploaded(file)}>
            <Icon name="file"/><span className="sa-file-picker__name">{file.filename}</span><small>{formatBytes(file.bytes,i18n.language)} · {file.purpose}</small>
            {!gate.allowed && <small className="sa-file-picker__reason">{t(gate.reasonKey ?? '')}</small>}
          </button></li>;})}</ul>}
    </Modal>
  </div>;
}
