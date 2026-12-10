#!/usr/bin/env python3
"""Builds a DEMO .QBMOBILE file (fake data). usage: make_demo.py out.qbmobile password"""
import sqlite3, sys, os, json, random, struct, datetime as dt, hashlib
from cryptography.hazmat.primitives.ciphers.aead import AESGCM
random.seed(7)
ITER = 600000
def encrypt(db_bytes, password):
    salt, iv = os.urandom(16), os.urandom(12)
    key = hashlib.pbkdf2_hmac('sha256', password.encode('utf-8'), salt, ITER, 32)
    header = b'QBMOBILE' + bytes([1]) + struct.pack('>I', ITER) + salt + iv
    return header + AESGCM(key).encrypt(iv, db_bytes, header)

out, pw = sys.argv[1], sys.argv[2]
tmp = out + '.db'
if os.path.exists(tmp): os.remove(tmp)
db = sqlite3.connect(tmp)
db.executescript(open(os.path.join(os.path.dirname(__file__), 'schema.sql')).read())

ACC = [('1000','النقدية بالخزينة','Bank',1),('1010','البنك الأهلي','Bank',1),('1100','العملاء','AccountsReceivable',0),
 ('1200','المخزون','OtherCurrentAsset',0),('1500','الأصول الثابتة','FixedAsset',0),('2000','الموردين','AccountsPayable',0),
 ('3000','رأس المال','Equity',0),('4000','المبيعات','Income',0),('5000','تكلفة البضاعة المباعة','CostOfGoodsSold',0),
 ('6000','إيجار','Expense',0),('6010','مرتبات','Expense',0),('6020','كهرباء ومياه','Expense',0),('6030','تسويق وإعلان','Expense',0)]
name = {a[0]:a[1] for a in ACC}
CUST = ['شركة الأمل للمقاولات','مؤسسة النور','مكتبة المعرفة','مطعم السلطان','صيدلية الشفاء','محمد عبد الله للتجارة','شركة البحر المتوسط','مصنع الدلتا للبلاستيك','معرض الأهرام للأثاث','عيادة د. سمير','مدرسة المستقبل','شركة الفجر للنقل']
VEND = ['شركة المتحدة للتوريدات','مصنع الإسكندرية للورق','الشرق للاستيراد','مؤسسة الصفا','شركة النيل للطاقة','مطبعة الحديثة','مخازن السلام','شركة التقنية الحديثة']
ITEMS = [('منتج أ - ورق A4','Inventory',95,420),('منتج ب - أحبار طباعة','Inventory',210,85),('منتج ج - أقلام','Inventory',12,2600),('منتج د - ملفات','Inventory',18,940),('خدمة صيانة','Service',350,0),('خدمة توصيل','Service',80,0)]
cust = [(f'C{i+1}',n,f'01{random.choice("012")}{random.randint(10000000,99999999)}',f'{random.randint(1,80)} شارع {random.choice(["الجمهورية","النصر","فؤاد","الحرية","سعد زغلول"])}، الإسكندرية') for i,n in enumerate(CUST)]
vend = [(f'V{i+1}',n,f'01{random.choice("012")}{random.randint(10000000,99999999)}',f'المنطقة الصناعية {random.randint(1,9)}، القاهرة') for i,n in enumerate(VEND)]
txns, lines = [], []
def add(date, typ, ref, pk, pid, pname, memo, amount, ls, open_bal=0.0):
    tid = f'T{len(txns)+1:04d}'
    other = '1100' if typ in ('Invoice','CreditMemo') else ('2000' if typ in ('Bill','BillPayment') else '')
    bank = next((a for a,d,c,desc in ls if a in ('1000','1010')), '') if typ in ('Payment','BillPayment','Check') else ''
    txns.append([tid, date.isoformat(), typ, ref, pk, pid, pname, memo, round(amount,2), round(open_bal,2), other, name.get(other,''), bank, name.get(bank,'')])
    for n,(a,d,c,desc) in enumerate(ls, 1):
        cp = 1 if (a in ('1100','2000') or (a in ('1000','1010') and typ in ('Payment','BillPayment','Check'))) else 0
        lines.append((tid, n, name.get(a,a), desc, round(d,2), round(c,2), 'debit' if d else 'credit', round(d if d else c,2), a, name.get(a,''), '', '', '', '', cp))
    return tid
D = dt.date
add(D(2026,1,1),'JournalEntry','JE-1','','', '', 'قيد افتتاحي',650000,[('1010',300000,0,'رصيد افتتاحي'),('1200',150000,0,'مخزون أول المدة'),('1500',200000,0,'أصول ثابتة'),('3000',0,650000,'رأس المال')])
invs, bills = [], []
inv_no, bill_no, rc_no, py_no = 1000, 500, 0, 0
today = D(2026,12,5)
d = D(2026,1,3)
while d <= today:
    if d.weekday() not in (4,):  # no Friday
        if random.random() < .42:
            c = random.choice(cust); amt = round(random.randint(15,160)*random.choice([100,200,300,450]),2); inv_no += 1
            tid = add(d,'Invoice',f'INV-{inv_no}','customer',c[0],c[1],'فاتورة مبيعات',amt,[('1100',amt,0,c[1]),('4000',0,amt,'مبيعات'),('5000',amt*.62,0,'تكلفة'),('1200',0,amt*.62,'مخزون')],amt)
            invs.append([tid,c,amt,d])
        if random.random() < .2:
            v = random.choice(vend); amt = round(random.randint(10,90)*random.choice([100,200,300]),2); bill_no += 1
            tid = add(d,'Bill',f'BILL-{bill_no}','vendor',v[0],v[1],'فاتورة مشتريات',amt,[('1200',amt,0,'بضاعة'),('2000',0,amt,v[1])],amt)
            bills.append([tid,v,amt,d])
    d += dt.timedelta(days=1)
# monthly expenses
for m in range(1,13):
    dd = D(2026,m,1)
    if dd > today: break
    for acc,amt,memo in [('6000',9000,'إيجار الشهر'),('6010',42000,'مرتبات الشهر'),('6020',random.randint(1800,3200),'فواتير الكهرباء والمياه'),('6030',random.randint(2000,6000),'إعلانات')]:
        add(dd+dt.timedelta(days=4),'Check',f'CHK-{len(txns)}','','','',memo,amt,[(acc,amt,0,memo),('1010',0,amt,'بنك')])
def settle(lst, kind):
    global rc_no, py_no
    for rec in lst:
        tid,p,amt,day = rec
        age = (today-day).days
        if age > 25 or random.random() < .15 and age > 10:   # older ones mostly settled
            if random.random() < .82:
                pay_day = min(today, day + dt.timedelta(days=random.randint(5,35)))
                tx = next(t for t in txns if t[0]==tid)
                tx[9] = 0.0
                bank = random.choice(['1000','1010'])
                if kind=='c':
                    rc_no += 1
                    add(pay_day,'Payment',f'RCPT-{rc_no}','customer',p[0],p[1],'تحصيل فاتورة '+tx[3],amt,[(bank,amt,0,'تحصيل'),('1100',0,amt,p[1])])
                else:
                    py_no += 1
                    add(pay_day,'BillPayment',f'PAY-{py_no}','vendor',p[0],p[1],'سداد فاتورة '+tx[3],amt,[('2000',amt,0,p[1]),(bank,0,amt,'سداد')])
settle(invs,'c'); settle(bills,'v')
# two credit memos
for c in (cust[1], cust[4]):
    amt = 1200.0
    add(D(2026,11,12),'CreditMemo','CM-'+c[0],'customer',c[0],c[1],'مرتجع مبيعات',amt,[('4000',amt,0,'مرتجع'),('1100',0,amt,c[1])],-amt)
txns.sort(key=lambda t:(t[1],t[0]))
db.executemany('INSERT INTO transactions VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?)', txns)
db.executemany('INSERT INTO txn_lines VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)', lines)

bal = {a[0]:0.0 for a in ACC}
for l in lines: bal[l[8]] += l[4]-l[5]
TYPE_SIGN = {'Bank':1,'AccountsReceivable':1,'OtherCurrentAsset':1,'FixedAsset':1,'CostOfGoodsSold':1,'Expense':1}
db.executemany('INSERT INTO accounts VALUES(?,?,?,?,?,?)', [(a[0],a[1],a[2],a[2] if False else a[2],0,0) for a in []])
for a in ACC:
    s = 1 if a[2] in TYPE_SIGN else -1
    db.execute('INSERT INTO accounts VALUES(?,?,?,?,?,?)',(a[0],a[0],a[1],a[2],round(bal[a[0]]*s,2),a[3]))
def pbal(kind,pid): return round(sum(t[9] for t in txns if t[4]==kind and t[5]==pid),2)
for c in cust: db.execute('INSERT INTO customers VALUES(?,?,?,?,?)',(*c,pbal('customer',c[0])))
for v in vend: db.execute('INSERT INTO vendors VALUES(?,?,?,?,?)',(*v,pbal('vendor',v[0])))
for i,it in enumerate(ITEMS,1): db.execute('INSERT INTO items VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?)',(f'I{i}',it[0],it[1],it[2],it[3],'4000',name['4000'],'5000',name['5000'],'1200',name['1200'],'',''))

def rep(key,title,cols,rows,status='ok',note=''):
    db.execute('INSERT INTO reports VALUES(?,?,?,?,?,?)',(key,title,status,note,json.dumps(cols,ensure_ascii=False),json.dumps(rows,ensure_ascii=False)))
f = lambda x: round(x,2)
inc = [(a[1],-bal[a[0]]) for a in ACC if a[2]=='Income']; cogs=[(a[1],bal[a[0]]) for a in ACC if a[2]=='CostOfGoodsSold']; exp=[(a[1],bal[a[0]]) for a in ACC if a[2]=='Expense']
ti,tc,te = sum(x for _,x in inc), sum(x for _,x in cogs), sum(x for _,x in exp)
rows=[['الإيرادات','']]+[[n,f(x)] for n,x in inc]+[['إجمالي الإيرادات',f(ti)],['تكلفة البضاعة المباعة','']]+[[n,f(x)] for n,x in cogs]+[['مجمل الربح',f(ti-tc)],['المصروفات','']]+[[n,f(x)] for n,x in exp]+[['إجمالي المصروفات',f(te)],['صافي الربح',f(ti-tc-te)]]
rep('pnl','الأرباح والخسائر',['البند','المبلغ'],rows)
net = ti-tc-te
def grp(t): return [(a[1],bal[a[0]]*(1 if a[2] in TYPE_SIGN else -1)) for a in ACC if a[2] in t]
A = grp({'Bank','AccountsReceivable','OtherCurrentAsset','FixedAsset'}); L=grp({'AccountsPayable'}); E=grp({'Equity'})
rows=[['الأصول','']]+[[n,f(x)] for n,x in A]+[['إجمالي الأصول',f(sum(x for _,x in A))],['الخصوم','']]+[[n,f(x)] for n,x in L]+[['حقوق الملكية','']]+[[n,f(x)] for n,x in E]+[['صافي ربح الفترة',f(net)],['إجمالي الخصوم وحقوق الملكية',f(sum(x for _,x in L)+sum(x for _,x in E)+net)]]
rep('bs','الميزانية العمومية',['البند','المبلغ'],rows)
rows=[[a[0]+' '+a[1],f(max(bal[a[0]],0)),f(max(-bal[a[0]],0))] for a in ACC]
rows.append(['الإجمالي',f(sum(r[1] for r in rows)),f(sum(r[2] for r in rows))])
rep('tb','ميزان المراجعة',['الحساب','مدين','دائن'],rows)
def aging(kind,lst):
    rows=[]; tot=[0]*5
    for p in lst:
        b=[0.0]*4
        for t in txns:
            if t[4]==kind and t[5]==p[0] and t[9]!=0:
                age=(D(2026,12,9)-D.fromisoformat(t[1])).days
                b[0 if age<=30 else 1 if age<=60 else 2 if age<=90 else 3]+=t[9]
        if any(b): rows.append([p[1]]+[f(x) for x in b]+[f(sum(b))]); tot=[tot[i]+x for i,x in enumerate(b+[sum(b)])]
    rows.append(['الإجمالي']+[f(x) for x in tot]); return rows
cols=['الاسم','0-30','31-60','61-90','أكثر من 90','الإجمالي']
rep('ar_aging','أعمار ديون العملاء',cols,aging('customer',cust)); rep('ap_aging','أعمار ديون الموردين',cols,aging('vendor',vend))
sbc=sorted([[c[1],f(sum(t[8] for t in txns if t[2]=='Invoice' and t[5]==c[0]))] for c in cust],key=lambda r:-r[1])
rep('sales_by_customer','المبيعات حسب العميل',['العميل','المبيعات'],sbc)
ebv=sorted([[v[1],f(sum(t[8] for t in txns if t[2]=='Bill' and t[5]==v[0]))] for v in vend],key=lambda r:-r[1])
rep('exp_by_vendor','المشتريات حسب المورد',['المورد','المشتريات'],ebv)
rep('cash','أرصدة النقدية والبنوك',['الحساب','الرصيد'],[[a[1],f(bal[a[0]])] for a in ACC if a[3]]+[['الإجمالي',f(sum(bal[a[0]] for a in ACC if a[3]))]])
rep('gl','دفتر الأستاذ العام',['التاريخ','المرجع','البيان','مدين','دائن'],[[t[1],t[3],t[7],f(sum(l[4] for l in lines if l[0]==t[0])),f(sum(l[5] for l in lines if l[0]==t[0]))] for t in txns[:200]])
rep('inv_val','تقييم المخزون التفصيلي',[],[],'unavailable','هذا مثال على تقرير غير متاح: لا يتم اختلاق بيانات ناقصة، ويظهر السبب هنا.')

meta = {'format_version':'1','company_name':'شركة النيل للتجارة (بيانات تجريبية)','address':'12 شارع الكورنيش، الإسكندرية','phone':'0100 555 1234','currency':'EGP','currency_symbol':'ج.م',
 'fiscal_year_start':'2026-01-01','period_from':'2026-01-01','period_to':'2026-12-31','export_date':'2026-12-09T20:50:00','source':'DEMO - بيانات وهمية للتجربة فقط','is_demo':'1'}
db.executemany('INSERT INTO meta VALUES(?,?)', meta.items())
db.commit(); db.execute('VACUUM'); db.close()
raw = open(tmp,'rb').read(); os.remove(tmp)
open(out,'wb').write(encrypt(raw, pw))
plain = os.path.join(os.path.dirname(out), 'demo_plain.TEFA')
open(plain,'wb').write(b'QBMOBILE' + bytes([2]) + raw)
print('plain', plain)
print('ok', out, len(txns),'txns', 'TB', rows[-1])
