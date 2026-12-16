import http from 'k6/http';
import exec from 'k6/execution';
import { Counter, Trend, Rate } from 'k6/metrics';
const base = 'http://edge/api/v1';
const trip = base + '/trips/20000000-0000-0000-0000-000000000001';
const scenario = (rate, startTime, duration='120s') => ({
    executor:'constant-arrival-rate', rate, timeUnit:'1s', duration, startTime, preAllocatedVUs:10, maxVUs:40
});
export const options = {
    scenarios:{warm:scenario(10,'0s','30s'), normal:scenario(10,'30s'), high:scenario(50,'150s')},
    summaryTrendStats:['avg','med','p(95)','p(99)','max']
};
const times={}, counts={}, errors={};
for (const phase of ['normal','high']) {
    errors[phase]=new Rate(phase+'_errors');
    for (const name of ['all','expenses','settlement','write']) times[phase+name]=new Trend(phase+'_'+name,true);
    for (const name of ['webui','webui1','webui2','write']) counts[phase+name]=new Counter(phase+'_'+name+'_count');
}
export function setup(){
    const res=http.post(base+'/auth/token',JSON.stringify({email:'load@example.test'}),{headers:{'Content-Type':'application/json'}});
    if(res.status!==200) throw Error('token '+res.status);
    return res.json('accessToken');
}
export default function(token){
    const phase=exec.scenario.name;
    const i=exec.scenario.iterationInTest%10;
    const op=i===9?'write':i<5?'expenses':'settlement';
    const params={headers:{Authorization:'Bearer '+token,'Content-Type':'application/json'}};
    const res=op==='write'?http.patch(base+'/expenses/75ef2a36-7ad3-7fb7-7152-706530c33e7e',JSON.stringify({value:100}),params):http.get(trip+'/'+op,params);
    if(phase==='warm') return;
    const node=res.headers['X-Instance'];
    const key=phase+(op==='write'?'write':node);
    errors[phase].add(res.status!==200 || !counts[key] || (op==='write' && node!=='webui'));
    if(counts[key]) counts[key].add(1);
    times[phase+op].add(res.timings.duration);
    times[phase+'all'].add(res.timings.duration);
}
