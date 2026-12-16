"""Check provisioned data via the same Grafana proxy as the dashboard."""
from pathlib import Path
import base64
import json
import urllib.parse
import urllib.request

password = next(line.partition('=')[2] for line in Path('.env').read_text().splitlines() if line.startswith('LAB_PASSWORD='))
auth = base64.b64encode(('admin:'+password).encode()).decode()


def api(path, **params):
    url = 'http://127.0.0.1:8080/monitoring/api/' + path
    if params:
        url += '?' + urllib.parse.urlencode(params)
    with urllib.request.urlopen(urllib.request.Request(url, headers={'Authorization':'Basic '+auth}),timeout=12) as res:
        return json.load(res)


if __name__=='__main__':
    print(api('dashboards/uid/tripsplit')['dashboard']['title'])
    proxy='datasources/proxy/uid/'
    series = api(proxy+'prometheus/api/v1/query',query='up{job="tripsplit"}')['data']['result']
    up = {s['metric']['instance'].split(':')[0] for s in series if s['value'][1]=='1'}
    logged = set(api(proxy+'loki/loki/api/v1/label/instance/values')['data'])
    print('up',sorted(up),'logs',sorted(logged))
    expected = {n+i for n in ('webui','mirror','users','trips','expenses') for i in ('','1','2')}
    assert expected <= up and up <= logged
