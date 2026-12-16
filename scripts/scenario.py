import json
import subprocess
import sys
import time
import uuid
from concurrent.futures import ThreadPoolExecutor
from verify import call, token_for
from monitor import api

user = '10000000-0000-0000-0000-000000000001'
payload = dict(name='Lunch',type='food',value=220,payerId=user,consumerIds=[user])


def trace(tid):
    for _ in range(12):
        try:
            data=api('datasources/proxy/uid/tempo/api/traces/'+tid)
            if data.get('batches') or data.get('resourceSpans'):
                break
        except Exception:
            pass
        time.sleep(2)
    else:
        raise RuntimeError('No trace '+tid)
    services=set()
    for batch in data.get('batches',data.get('resourceSpans',[])):
        attrs={a['key']:a['value'].get('stringValue') for a in batch['resource']['attributes']}
        services.add(attrs['service.name'])
        for scope in batch.get('scopeSpans',[]):
            for span in scope['spans']:
                print(attrs['service.name'],attrs.get('service.instance.id'),span['name'],span.get('status',{}))
    return services


def scenario(failure=False):
    token=token_for('')
    trip=json.loads(call('/api/v1/trips','POST',dict(name='SOA '+str(uuid.uuid4())[:8],currency='RUB'),
                         token,expected=201)[1])['id']
    route='/api/v1/trips/'+trip
    key=str(uuid.uuid4())
    def create(prefix='',code=201,data=payload):
        return call(prefix+route+'/expenses','POST',data,token,expected=code,key=key)

    time.sleep(1)
    if failure:
        container=subprocess.check_output(['docker','compose','ps','-q','users'],text=True).strip()
        try:
            subprocess.run(['docker','stop',container],check=True)
            time.sleep(13)
            started=time.monotonic()
            _,_,h=create(code=503)
            failed=h['X-Correlation-ID']
            print('503',failed,round(time.monotonic()-started,3),'s')
            assert json.loads(call(route+'/expenses',token=token)[1])['total']==0
        finally:
            subprocess.run(['docker','start',container],check=True)
            time.sleep(12)
    with ThreadPoolExecutor(2) as workers:
        results=list(workers.map(create,['','/mirror']))
    ids={json.loads(body)['id'] for _,body,_ in results}
    assert len(ids)==1
    tid=results[0][2]['X-Correlation-ID']
    print('201',tid,'expense',ids)
    create(code=409,data=dict(payload,value=221))
    time.sleep(1)
    assert json.loads(call(route+'/expenses',token=token)[1])['total']==1
    assert json.loads(call('/mirror'+route+'/settlement',token=token)[1])['totalSpent']==220
    receipt=json.loads(call(route+'/receipts','POST',dict(name='Lunch',date='2026-12-16'),token,expected=201)[1])
    assert json.loads(call('/api/v1/receipts/'+receipt['id'],token=token)[1])['id']==receipt['id']
    print('replay/conflict, settlement and receipts OK')
    time.sleep(7)
    for _,_,headers in results:
        services=trace(headers['X-Correlation-ID'])
        assert {'users','trips','expenses','gateway'} <= services, services
    if failure:
        trace(failed)

if __name__=='__main__':
    scenario('--failure' in sys.argv)
