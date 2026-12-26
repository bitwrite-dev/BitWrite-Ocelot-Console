import { apiRequest } from './client'

export interface GatewayDeploymentState {
  gatewayId: string; status: string; receivedAt: string|null; validatedAt: string|null;
  appliedAt: string|null; healthyAt: string|null; isValid: boolean|null; failedAt: string|null; failureReason: string|null
}
export interface Publication {
  id:string; snapshotVersion:number; status:string; initiatedBy:string; startedAt:string; completedAt:string|null;
  failureReason:string|null; gatewayStates:GatewayDeploymentState[]
}
export interface PublicationList { publications:Publication[]; totalCount:number; page:number; pageSize:number }
export interface CurrentPublication { current:Publication|null; history:Publication[] }
export interface GatewayProgress {
  gatewayId:string; gatewayName:string; status:string; receivedAt:string|null; validatedAt:string|null;
  appliedAt:string|null; healthyAt:string|null; failedAt:string|null; isValid:boolean|null; failureReason:string|null
}
export interface PublicationProgress {
  publicationId:string; snapshotVersion:number; status:string; progressPercentage:number;
  gatewayProgress:GatewayProgress[]; startedAt:string; completedAt:string|null; failureReason:string|null
}
export interface CreatePublicationResult { publicationId:string; snapshotVersion:number; status:string; gatewayProgress:GatewayProgress[] }
export function getPublications(page=1,pageSize=20,signal?:AbortSignal){
 const q=new URLSearchParams({page:String(page),pageSize:String(pageSize)})
 return apiRequest<PublicationList>(`/api/v1/publications?${q}`,{signal,environmentScoped:true})
}
export function getCurrentPublication(signal?:AbortSignal){
 return apiRequest<CurrentPublication>('/api/v1/publications/current',{signal,environmentScoped:true})
}
export function getPublication(id:string,signal?:AbortSignal){
 return apiRequest<Publication>(`/api/v1/publications/${encodeURIComponent(id)}`,{signal,environmentScoped:true})
}
export function getPublicationProgress(id:string,signal?:AbortSignal){
 return apiRequest<PublicationProgress>(`/api/v1/publications/${encodeURIComponent(id)}/progress`,{signal,environmentScoped:true})
}
export function createPublication(snapshotVersion:number,initiatedBy:string,environment:string){
 return apiRequest<CreatePublicationResult>('/api/v1/publications/create',{method:'POST',environmentScoped:true,body:JSON.stringify({snapshotVersion:String(snapshotVersion),initiatedBy,environment})})
}
export function executePublication(id:string,initiatedBy:string,environment:string){
 return apiRequest<{publicationId:string}>(`/api/v1/publications/${encodeURIComponent(id)}/execute`,{method:'POST',environmentScoped:true,body:JSON.stringify({initiatedBy,environment})})
}
export function cancelPublication(id:string,initiatedBy:string){
 return apiRequest<void>(`/api/v1/publications/${encodeURIComponent(id)}/cancel`,{method:'POST',environmentScoped:true,body:JSON.stringify({initiatedBy})})
}
