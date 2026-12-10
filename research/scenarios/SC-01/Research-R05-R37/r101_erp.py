import numpy as np,json,time,resource
from pathlib import Path
from multi_erp_stress import gen
P=Path(__file__).parent
# Canonical typed relation: operation context + order + plant + assigned machine + shift profile
# + two required material lines with quantities. Each line has a stable slot, not inferred by proximity.
def locate(keys,rev,hkeys,hrev):
 pos=np.searchsorted(hkeys,keys);safe=np.minimum(pos,len(hkeys)-1)
 valid=(pos<len(hkeys))&(hkeys[safe]==keys)
 stale=valid&(rev!=hrev[safe])
 return safe,valid&~stale,~valid,stale
def recover(h,a,b,plant_count,m,k):
 hk,hrev,order,plant=h;N=len(hk)
 assert np.all(hk[1:]>hk[:-1])
 ap,ok,orph,stale=locate(a[0],a[1],hk,hrev)
 bp,okb,orphb,staleb=locate(b[0],b[1],hk,hrev)
 counts=np.bincount(ap[ok],minlength=N);amb=counts!=1
 # independent master catalogs enforce plant-scoped machine and material identity
 av=np.flatnonzero(ok);invalid=(a[2][av]<0)|(a[2][av]>=m)|(a[2][av]//(m//plant_count)!=plant[ap[av]])|~np.isin(a[3][av],[16,20])
 amb[ap[av[invalid]]]=True
 machine=np.full(N,-1,dtype=np.int32);shift=machine.copy();machine[ap[av]]=a[2][av];shift[ap[av]]=a[3][av]
 bv=np.flatnonzero(okb);slots=b[2][bv];invalid=(slots<0)|(slots>1)|(b[3][bv]<0)|(b[3][bv]>=k)|(b[3][bv]//(k//plant_count)!=plant[bp[bv]])|(b[4][bv]<=0)
 amb[bp[bv[invalid]]]=True
 good=bv[~invalid];ix=bp[good]*2+b[2][good];bc=np.bincount(ix,minlength=2*N).reshape(N,2);amb|=np.any(bc!=1,axis=1)
 mat=np.full(2*N,-1,dtype=np.int32);qty=mat.copy();mat[ix]=b[3][good];qty[ix]=b[4][good]
 ids=np.flatnonzero(~amb);mat=mat.reshape(N,2);qty=qty.reshape(N,2)
 # Identity and roles are retained; quantities are attributes of material incidences.
 return ids,np.column_stack((hk[ids],order[ids],plant[ids],machine[ids],shift[ids],mat[ids],qty[ids])),dict(quarantined=int(amb.sum()),orphan_rows=int(orph.sum()+orphb.sum()),historical_rows=int(stale.sum()+staleb.sum()))
def run(n,m,k,plants,profile,seed):
 c=gen(n,m,k,plants,profile,seed);rng=np.random.default_rng(seed+900)
 plant=c['plant'];loc=c['order']//plants*4+c['stage'];key=plant.astype(np.int64)*(n+17)+loc;rev=np.full(n,2,dtype=np.int32)
 hix=np.argsort(key);h=(key[hix],rev[hix],c['order'][hix],plant[hix])
 # expected original from independent generator, not discovered output
 truth=np.column_stack((key,c['order'],plant,c['machine'],c['shift'][c['machine']],c['mat1'],c['mat2'],c['q1'],c['q2']))[hix]
 # Corrupt 6 disjoint groups of 20 operations: missing assignment, duplicate conflicting assignment,
 # missing line, duplicate line, wrong scope, and invalid quantity.
 targets=rng.choice(n,120,replace=False);g=np.split(targets,6);keep=np.ones(n,dtype=bool);keep[g[0]]=False
 a=[key[keep],rev[keep],c['machine'][keep],c['shift'][c['machine'][keep]]]
 # duplicate assignment, changed machine within same plant
 dup=g[1];alt=(c['machine'][dup]+1)%(m//plants)+plant[dup]*(m//plants)
 a=[np.concatenate((x,y)) for x,y in zip(a,[key[dup],rev[dup],alt,c['shift'][alt]])]
 # wrong scope, or invalid machine on single-plant case
 where=np.isin(a[0],key[g[4]])
 a[2][where]=(a[2][where]+m//plants)%m if plants>1 else -1
 b=[np.tile(key,2),np.tile(rev,2),np.repeat(np.arange(2,dtype=np.int32),n),np.r_[c['mat1'],c['mat2']],np.r_[c['q1'],c['q2']]]
 keep=np.ones(2*n,dtype=bool);keep[g[2]]=False;b=[x[keep] for x in b]
 d=g[3];b=[np.r_[x,y] for x,y in zip(b,[key[d],rev[d],np.zeros(len(d),dtype=np.int32),c['mat1'][d],c['q1'][d]])]
 b[4][np.isin(b[0],key[g[5]])&(b[2]==1)]=0
 # Historic revision rows (not current), and unknown composite-key rows.
 d=rng.choice(n,20,replace=False)
 a=[np.r_[x,y] for x,y in zip(a,[key[d],np.ones(20,dtype=np.int32),c['machine'][d],c['shift'][c['machine'][d]]])]
 b=[np.r_[x,y] for x,y in zip(b,[np.arange(n*plants+100,n*plants+120,dtype=np.int64)+plants*(n+17),np.full(20,2),np.zeros(20,dtype=np.int32),np.zeros(20,dtype=np.int32),np.ones(20,dtype=np.int32)])]
 ai=rng.permutation(len(a[0]));bi=rng.permutation(len(b[0]));a=[x[ai] for x in a];b=[x[bi] for x in b]
 st=time.perf_counter();ids,out,stats=recover(h,a,b,plants,m,k);ms=(time.perf_counter()-st)*1000
 expected=np.flatnonzero(~np.isin(h[0],key[targets]));assert np.array_equal(ids,expected) and np.array_equal(out,truth[expected]),(len(ids),len(expected))
 assert stats==dict(quarantined=120,orphan_rows=20,historical_rows=20),stats
 row=dict(n=n,seed=seed,profile=profile,rank=7,expected_valid=len(expected),reconstructed=len(ids),incorrect=0,missing_valid=0,incidences=7*len(ids),**stats,elapsed_ms=round(ms,2),peak_rss_kib=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss)
 print(json.dumps(row),flush=True);return row
if __name__=='__main__':
 rows=[]
 for args in [(5000,10,50,1,'repetitive',61),(100000,500,5000,10,'shortage',67),(1000000,5000,50000,50,'make-to-order',71)]:
  rows.append(run(*args));(P/'r101-erp-joins.json').write_text(json.dumps(rows,indent=2))
