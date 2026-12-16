"""Run in full mode on an otherwise idle demo stack."""
import collections
import subprocess
import datetime
from verify import call, token_for, expense

token = token_for('')
start = datetime.datetime.now(datetime.timezone.utc).isoformat()
for _ in range(40):
    call(expense, token=token)
    call('/api/v1/users/me', token=token)
logs = subprocess.check_output(['docker','compose','logs','--since',start,'edge'],text=True)
for service in ['users','trips','expenses']:
    marker = 'services '+service+'_read/'
    nodes = collections.Counter(line.split(marker)[1].split()[0] for line in logs.splitlines() if marker in line)
    print(service, dict(nodes))
    assert sum(nodes.values())==40
    for suffix, expected in [('',20),('1',10),('2',10)]:
        assert abs(nodes[service+suffix]-expected)<=2
