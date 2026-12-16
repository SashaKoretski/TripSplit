import json
import gzip
import statistics
from pathlib import Path

root = Path(__file__).resolve().parent
print('| Run | RPS target | RPS actual | p50 | p95 | list p95 | settlement p95 | patch p95 | error % | reads | writes |')
print('|---|---:|---:|---:|---:|---:|---:|---:|---:|---|---:|')
for phase in ('before','after'):
    for i in range(1,4):
        name = f'{phase}-{i}'
        path = root/(name+'.json')
        if not path.exists(): continue
        metrics = json.loads(path.read_text())['metrics']
        samples = {}
        with gzip.open(root/(name+'.gz'),'rt') as raw:
            for line in raw:
                entry = json.loads(line)
                if entry['type']=='Point':
                    samples.setdefault(entry['metric'],[]).append(entry['data']['value'])
        for key,rate in [('normal_',10),('high_',50)]:
            def series(op): return samples[key+op]
            def p95(op):
                value=statistics.quantiles(series(op),n=100,method='inclusive')[94]
                assert abs(value-metrics[key+op]['p(95)'])<0.001
                return round(value,2)
            counts=[int(sum(series(n+'_count'))) for n in ['webui','webui1','webui2','write']]
            total=len(series('all'))
            print('| '+name,rate,round(total/120,2),round(statistics.median(series('all')),2),
                  *(p95(op) for op in ['all','expenses','settlement','write']),
                  round(100*statistics.mean(series('errors')),3),'/'.join(map(str,counts[:3])),str(counts[-1])+' |',sep=' | ')
