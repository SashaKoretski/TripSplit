"""Run after starting the stack and applying load-tests/seed.sql."""
import collections
from http.cookiejar import CookieJar
import json
import re
import subprocess
import sys
import time
import urllib.error
import urllib.parse
import urllib.request as http
import uuid

base = 'http://127.0.0.1:8080'
expense = '/api/v1/expenses/75ef2a36-7ad3-7fb7-7152-706530c33e7e'
email = 'load@example.test'


def call(path, method='GET', data=None, token=None, root=base, expected=200):
    headers = {'Content-Type': 'application/json'}
    if token:
        headers['Authorization'] = 'Bearer ' + token
    request = http.Request(root + path, None if data is None else json.dumps(data).encode(), headers, method=method)
    try:
        response = http.urlopen(request, timeout=8)
    except urllib.error.HTTPError as error:
        response = error
    with response:
        assert response.code == expected, (path, response.code, response.read()[:120])
        return response.headers.get('X-Instance'), response.read(), response.headers


def token_for(prefix):
    node, body, _ = call(prefix+'/api/v1/auth/token', 'POST', {'email':email})
    assert node == ('mirror' if prefix else 'webui')
    return json.loads(body)['accessToken']


def session(prefix):
    client = http.build_opener(http.HTTPCookieProcessor(CookieJar()))
    url = base + prefix
    page = client.open(url + '/Account/Login').read().decode()
    assert 'href="'+prefix+'/site.css"' in page
    csrf = re.search(r'name="__RequestVerificationToken"[^>]*value="([^"]+)"', page)[1]
    form = urllib.parse.urlencode({'__RequestVerificationToken':csrf,'LoginByEmail.Email':email})
    assert client.open(url+'/Account/LoginByEmail', form.encode()).url.startswith(url+'/Trips')
    time.sleep(2.2)
    nodes = set()
    for _ in range(12):
        with client.open(url+'/Trips') as res:
            html = res.read().decode()
            assert res.url.startswith(url+'/Trips') and 'Benchmark' in html
            assert 'action="'+prefix+'/Trips/Create"' in html
            assert 'action="'+prefix+'/api/v1/trips"' not in html
            nodes.add(res.headers['X-Instance'])
    assert len(nodes)==3, nodes
    print(prefix or '/', 'MVC session', sorted(nodes))


def proxy_cache(prefix):
    for asset in ['/site.css', '/img/logo_ts.png']:
        path = prefix + asset + '?probe=' + uuid.uuid4().hex
        node, original, first = call(path)
        cached_node, cached, second = call(path)
        assert first['X-Cache'] == 'MISS' and node
        assert second['X-Cache'] == 'HIT' and not cached_node
        assert cached == original and int(second['Age']) >= 0
        print(prefix + asset, 'MISS -> HIT', len(cached), 'bytes')


def smoke():
    for prefix, name in [('', 'webui'),('/mirror','mirror')]:
        proxy_cache(prefix)
        token = token_for(prefix)
        reads = collections.Counter(call(prefix+expense, token=token)[0] for _ in range(40))
        print(name, dict(reads))
        assert reads == {name:20,name+'1':10,name+'2':10}
        assert call(prefix+expense,token=token)[2]['X-Cache'] == 'BYPASS'
        assert call(prefix+expense,'PATCH',{'value':100},token)[0] == name
        for port in ([9105,9106] if prefix else [9102,9103]):
            call(expense,'PATCH',{'value':999},token,'http://127.0.0.1:'+str(port),403)
        assert json.loads(call(prefix+expense,token=token)[1])['value']==100
        for path in ['/health','/ready','/status','/site.css','/img/logo_ts.png','/Account/Login']:
            headers=call(prefix+path)[2]
            assert headers['Server']=='TripSplit'
            if not path.endswith(('.png','.css')):
                assert headers['X-Cache'] == 'BYPASS'
            assert ('public' in headers['Cache-Control']) == path.endswith(('.png','.css'))
        session(prefix)
    for path in ['/management','/admin/']:
        call(path,expected=401)
    print('Routing, read-only guard, cache, sessions OK')


def failure():
    token=token_for('')
    for node in ['webui1','webui']:
        container = subprocess.check_output(['docker','compose','ps','-q',node],text=True).strip()
        try:
            subprocess.run(['docker','stop',container], check=True)
            time.sleep(13)
            reads=collections.Counter(call(expense,token=token)[0] for _ in range(12))
            assert node not in reads
            code=503 if node=='webui' else 200
            writer=call(expense,'PATCH',{'value':100},token,expected=code)[0]
            assert writer == (None if code==503 else 'webui')
            print(node,'down, GET',dict(reads),'PATCH',code,writer)
        finally:
            start=time.monotonic()
            subprocess.run(['docker','start',container],check=True)
        while time.monotonic()-start < 30:
            if node in {call(expense,token=token)[0] for _ in range(6)}:
                break
            time.sleep(1)
        else:
            raise RuntimeError(node+' recovery timeout')
        print(node,'back in',round(time.monotonic()-start,2),'s')
        assert call(expense,'PATCH',{'value':100},token)[0]=='webui'


if __name__=='__main__':
    failure() if '--failure' in sys.argv else smoke()
