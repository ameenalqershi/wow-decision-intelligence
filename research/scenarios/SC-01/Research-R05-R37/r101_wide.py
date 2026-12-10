import numpy as np,json,time,resource,math
from pathlib import Path
P=Path(__file__).parent
# Header manifest supplies expected role count; role slots retain multiplicity and semantic type.
def discover(rank,edge,slot,node,role):
 n=len(rank);valid=(edge>=0)&(edge<n)
 e=edge[valid];s=slot[valid];v=node[valid];r=role[valid]
 bad=(s<0)|(s>=rank[e])|(v<0)|(r<0)|(r>6)
 quarantine=np.zeros(n,dtype=bool);quarantine[e[bad]]=True
 e=e[~bad];s=s[~bad];v=v[~bad];r=r[~bad]
 order=np.lexsort((s,e));e=e[order];s=s[order];v=v[order];r=r[order]
 count=np.bincount(e,minlength=n);quarantine|=count!=rank
 same=(e[1:]==e[:-1])&(s[1:]==s[:-1]);quarantine[e[1:][same]]=True
 keep=~quarantine[e];return e[keep],s[keep],v[keep],r[keep],quarantine,int((~valid).sum())
def run(seed):
 rng=np.random.default_rng(seed);sizes=np.array([3,4,5,6,10,20,50,100,250,1000,10000])
 counts=np.array([30000,20000,20000,10000,10000,5000,2000,1000,200,50,8])
 rank=np.repeat(sizes,counts);n=len(rank);edges=np.repeat(np.arange(n),rank);off=np.r_[0,rank.cumsum()];slot=np.arange(len(edges))-np.repeat(off[:-1],rank)
 # These are synthetic role-specific IDs, with shared vertices across relations.
 node=rng.integers(0,500000,len(edges),dtype=np.int64);role=(slot%7).astype(np.int32)
 truth=(edges,slot,node,role)
 # 5 bad relations in each rank except largest rank (one missing, one duplicate, one invalid).
 targets=[];keep=np.ones(len(edges),dtype=bool);dups=[];invalid=[]
 for a,b in zip(np.r_[0,counts.cumsum()[:-1]],counts.cumsum()):
  t=rng.choice(np.arange(a,b),3,replace=False);targets.extend(t);keep[off[t[0]]]=False;dups.append(off[t[1]]);invalid.append(off[t[2]])
 e,s,v,r=[x[keep].copy() for x in truth]
 # duplicate slot, same member or conflicting role; missing counterpart cannot be invented
 e=np.r_[e,edges[dups],n+12];s=np.r_[s,slot[dups],0];v=np.r_[v,node[dups],1];r=np.r_[r,role[dups],0]
 invalidids=edges[invalid];v[np.isin(e,invalidids)&(s==0)]=-1
 ix=rng.permutation(len(e));st=time.perf_counter()
 a,b,c,d,bad,orph=discover(rank,e[ix],s[ix],v[ix],r[ix]);ms=(time.perf_counter()-st)*1000
 assert set(np.flatnonzero(bad))==set(targets) and orph==1
 good=~bad[edges]
 assert all(np.array_equal(x,y[good]) for x,y in zip((a,b,c,d),truth))
 # Same participant IDs in different roles or relation identities must not collapse.
 rank2=np.array([3,3,3]);e2=np.repeat(np.arange(3),3);s2=np.tile(np.arange(3),3);v2=np.tile([10,11,12],3);r2=np.array([0,1,2,1,0,2,0,1,2])
 x=discover(rank2,e2,s2,v2,r2);assert len(x[0])==9 and not x[4].any()
 return dict(relations=n,rank_max=int(sizes[-1]),total_incidence=len(edges),recovered=int(n-bad.sum()),quarantined=int(bad.sum()),wrong=0,orphan=orph,elapsed_ms=round(ms,2),peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss,by_rank=[dict(rank=int(s),generated=int(c),recovered=int(c-3)) for s,c in zip(sizes,counts)],role_identity_fixture='pass')
if __name__=='__main__':
 r=run(7711);print(json.dumps(r),flush=True);(P/'r101-wide-results.json').write_text(json.dumps(r,indent=2))
