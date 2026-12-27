import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowLeft, ArrowRight, CheckCircle2, CircleAlert, FileJson2, RefreshCw, ShieldCheck, X } from 'lucide-react'
import { Link, useNavigate } from 'react-router-dom'
import { useEnvironment } from '../../app/environment-context'
import { useAuth } from '../../app/auth-context'
import { environmentQueryKeys } from '../../api/query-keys'
import { createSnapshot, previewSnapshot } from '../../api/snapshots'
import { OcelotJsonPreview } from '../../components/OcelotJsonPreview'

const shortHash=(value:string)=>value.length>20?`${value.slice(0,12)}…${value.slice(-6)}`:value
function Validation({items}:{items:{rule:string;isValid:boolean;message:string|null}[]}){return items.length?<div className="snapshot-validation-list">{items.map((v,i)=><div key={v.rule+i}><span className={v.isValid?'snapshot-check-good':'snapshot-check-bad'}>{v.isValid?'✓':'!'}</span><span><strong>{v.rule}</strong><small>{v.message??(v.isValid?'Passed':'Failed')}</small></span></div>)}</div>:<p className="snapshot-muted-copy">No individual validation results were returned. This is not treated as an automatic pass.</p>}
export function CreateSnapshotPage(){
 const {environment}=useEnvironment(),{user}=useAuth(),navigate=useNavigate(),qc=useQueryClient()
 const preview=useQuery({queryKey:environmentQueryKeys.snapshots(environment??'none','preview'),queryFn:({signal})=>previewSnapshot(user?.username??'dashboard',signal),enabled:Boolean(environment),staleTime:0,retry:false})
 const create=useMutation({mutationFn:()=>createSnapshot(user?.username??'dashboard'),onSuccess:async s=>{await qc.invalidateQueries({queryKey:environmentQueryKeys.snapshots(environment!)});await qc.invalidateQueries({queryKey:['environment',environment,'draft-status']});navigate('/snapshots',{state:{createdVersion:s.version}})}})
 const data=preview.data
 const [activeArtifact,setActiveArtifact]=useState<'ocelot'|'extensions'|'manifest'>('ocelot')
 const artifact=activeArtifact==='ocelot'
  ?data?.artifacts?.ocelotJson??(data?.content&&data.hash?{fileName:'ocelot.json',sha256:data.hash,byteLength:new TextEncoder().encode(data.content).byteLength,content:data.content}:undefined)
  :activeArtifact==='extensions'?data?.artifacts?.extensionsJson:data?.artifacts?.manifestJson
 const canCreate=Boolean(data?.isValid&&data.content&&data.hash&&!create.isPending)
 return <div className="page-content snapshot-create-page"><div className="snapshot-back-link"><Link to="/snapshots"><ArrowLeft size={15}/>Snapshot inventory</Link></div><div className="page-heading"><div><div className="eyebrow">RELEASE MANAGEMENT / CAPTURE</div><h1>Create Snapshot</h1><p>Resolve and validate the current saved configuration before sealing a new immutable version.</p></div></div>
 {!environment?<div className="snapshot-empty-state"><CircleAlert size={23}/><strong>No Environment selected</strong><p>Select an Environment in Settings before creating a Snapshot.</p><Link to="/settings" className="snapshot-button snapshot-button--primary">Open Settings</Link></div>:<>
 <section className="snapshot-create-banner"><div className="snapshot-create-banner-icon"><FileJson2 size={23}/></div><div><span className="eyebrow">SOURCE · {environment.toUpperCase()}</span><h2>Current management state</h2><p>The backend resolves saved Routes, Services, Global Configuration and enabled Plugin configuration. No Snapshot is stored until you confirm.</p></div><span className="snapshot-readonly-label">READ ONLY SOURCE</span></section>
 <div className="snapshot-create-grid"><main className="snapshot-create-main">
  <section className="snapshot-create-card"><div className="snapshot-card-heading"><div><span className="eyebrow">STEP 01</span><h2>Resolve & validate</h2><p>Generate a server-side preview of the exact state that would be captured.</p></div><button className="snapshot-button snapshot-button--secondary" disabled={preview.isFetching} onClick={()=>void preview.refetch()}><RefreshCw size={14}/>{preview.isFetching?'Resolving…':data?'Refresh preview':'Resolve preview'}</button></div>
  {preview.isPending||preview.isFetching?<div className="snapshot-loading">Resolving configuration and running validation rules…</div>:preview.isError?<div className="snapshot-empty-state"><CircleAlert size={22}/><strong>Preview could not be generated</strong><p>{preview.error instanceof Error?preview.error.message:'The API could not resolve the current state.'}</p><button className="snapshot-button snapshot-button--secondary" onClick={()=>void preview.refetch()}>Try again</button></div>:data&&<>
   <div className={`snapshot-verdict ${data.isValid?'is-valid':'is-invalid'}`}>{data.isValid?<CheckCircle2 size={19}/>:<CircleAlert size={19}/>}<div><strong>{data.isValid?'Validation passed':'Validation requires attention'}</strong><span>{data.isValid?'The API reports that this configuration can be captured.':'Resolve validation failures before creating a Snapshot.'}</span></div><b>{data.validationResults.filter(v=>v.isValid).length}/{data.validationResults.length} passed</b></div>
   <div className="snapshot-preview-metrics"><div><small>NEXT VERSION</small><strong>#{data.nextVersion}</strong></div><div><small>ROUTES</small><strong>{data.routeCount}</strong></div><div><small>SERVICES</small><strong>{data.serviceCount}</strong></div><div><small>OCELOT</small><strong>{data.ocelotVersion}</strong></div></div>
   <div className="snapshot-hash-panel"><span>PREVIEW CONTENT HASH · SHA-256</span><code>{data.hash??'Not available'}</code></div>
   <div className="snapshot-validation-block"><div className="snapshot-card-heading"><div><h3>Validation results</h3><p>Rule outcomes reported by the backend.</p></div><span className="snapshot-validation-count">{data.validationResults.length} checks</span></div><Validation items={data.validationResults}/></div>
   <section className="snapshot-plugin-composition">
   <div className="snapshot-card-heading"><div><span className="eyebrow">PLUGIN COMPOSITION</span><h3>Resolved Plugin state</h3><p>Composition must reflect the current Environment Activation and Service/Route bindings—not the previous Snapshot.</p></div><span className="snapshot-composition-total">{data.pluginVersions.length} version refs</span></div>
   <div className="snapshot-composition-principle"><ShieldCheck size={17}/><p><strong>Current desired state only.</strong> Gateway activations and ServiceRoute bindings are resolved independently. Registered-but-inactive Plugins and removed bindings must not be carried forward from an older Snapshot.</p></div>
   <div className="snapshot-composition-scopes">
    <article><span className="snapshot-scope-icon gateway">G</span><div><strong>Gateway Plugins</strong><small>Environment-level active Plugins</small></div><span className="snapshot-scope-state">Resolver details pending</span></article>
    <article><span className="snapshot-scope-icon route">R</span><div><strong>ServiceRoute Plugins</strong><small>Global, Gateway, Service and Route bindings</small></div><span className="snapshot-scope-state">Resolver details pending</span></article>
    <article><span className="snapshot-scope-icon excluded">−</span><div><strong>Excluded Plugins</strong><small>Registered but inactive or not bound</small></div><span className="snapshot-scope-state">Resolver details pending</span></article>
   </div>
   <div className="snapshot-plugin-pins"><div><strong>Plugin version references returned by preview</strong><span>{data.pluginVersions.length} references</span></div>{data.pluginVersions.length?<div className="snapshot-plugin-tags">{data.pluginVersions.map((v,i)=><code key={v+i}>{v}</code>)}</div>:<small>The current Preview response returned no Plugin version references. This alone does not prove that the Environment has no active Plugins.</small>}</div>
   <p className="snapshot-composition-contract-note">Detailed per-Plugin identity, version lock, activation scope, route bindings and exclusion reasons will be populated when the Backend Preview contract exposes the resolved Plugin composition. No Plugin data is inferred or fabricated in the UI.</p>
  </section>
  </>}
  </section>
  <section className="snapshot-create-card snapshot-create-artifacts"><div className="snapshot-card-heading"><div><span className="eyebrow">STEP 02</span><h2>Snapshot artifact preview</h2><p>Inspect the three documents that form the immutable Snapshot package.</p></div><span className="snapshot-file-tag">3 ARTIFACTS</span></div>
   <div className="snapshot-create-artifact-tabs" role="tablist" aria-label="Snapshot artifact preview">
    <button role="tab" aria-selected={activeArtifact==='ocelot'} className={activeArtifact==='ocelot'?'is-active':''} onClick={()=>setActiveArtifact('ocelot')}>ocelot.json</button>
    <button role="tab" aria-selected={activeArtifact==='extensions'} className={activeArtifact==='extensions'?'is-active':''} onClick={()=>setActiveArtifact('extensions')}>bitwrite.extensions.json</button>
    <button role="tab" aria-selected={activeArtifact==='manifest'} className={activeArtifact==='manifest'?'is-active':''} onClick={()=>setActiveArtifact('manifest')}>manifest.json</button>
   </div>
   {artifact?<><OcelotJsonPreview value={(()=>{try{return JSON.parse(artifact.content)}catch{return artifact.content}})()} label="RESOLVED ARTIFACT" title={artifact.fileName} className="snapshot-artifact-json-preview"/><div className="snapshot-artifact-meta"><span>{artifact.byteLength.toLocaleString()} bytes · SHA-256 {shortHash(artifact.sha256)}</span></div>{data?.artifacts&&<div className="snapshot-artifact-meta"><span>Artifact set aggregate SHA-256 · {shortHash(data.artifacts.aggregateHash)}</span></div>}</>:<div className="snapshot-artifact-pending"><FileJson2 size={22}/><strong>{activeArtifact==='ocelot'?'ocelot.json':activeArtifact==='extensions'?'bitwrite.extensions.json':'manifest.json'}</strong><p>{data?'The backend could not resolve this artifact for the current management state. Review the validation results above.':'The artifact will appear after automatic Resolve &amp; Validate completes.'}</p><span>PREVIEW ARTIFACT NOT AVAILABLE</span></div>}
  </section>
 </main>
 <aside className="snapshot-create-aside"><div className="snapshot-seal-card"><div className="snapshot-seal-icon"><ShieldCheck size={25}/></div><span className="eyebrow">IMMUTABLE CAPTURE</span><h2>Seal this release</h2><p>Creating a Snapshot stores the resolved configuration as an immutable version. It does not publish or change running Gateways.</p><div className="snapshot-seal-summary"><div><span>Environment</span><strong>{environment}</strong></div><div><span>Next version</span><strong>{data?`#${data.nextVersion}`:'Awaiting preview'}</strong></div><div><span>Validation</span><strong>{data?(data.isValid?'Passed':'Failed'):'Not run'}</strong></div></div>{create.error&&<p className="snapshot-inline-error">{create.error.message}</p>}<button className="snapshot-button snapshot-button--primary snapshot-full-button" disabled={!canCreate} onClick={()=>create.mutate()}>{create.isPending?'Creating Snapshot…':'Create immutable Snapshot'}<ArrowRight size={16}/></button><small className="snapshot-seal-note">The API validates again at creation time. Preview is not a reservation.</small></div><div className="snapshot-create-tip"><ShieldCheck size={17}/><p><strong>Desired state is not runtime state.</strong> A new Snapshot is only a saved release artifact. Publish it later when ready.</p></div></aside></div>
 <div className="snapshot-create-footer"><Link to="/snapshots"><X size={15}/>Cancel and return to inventory</Link><span>NO GATEWAY CHANGES UNTIL PUBLICATION</span></div>
 </>}
 </div>
}
