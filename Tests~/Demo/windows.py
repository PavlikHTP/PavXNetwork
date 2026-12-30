import ctypes as c
from ctypes import wintypes as w
from pathlib import Path
import time,sys,os,signal
import cv2
sys.path.insert(0,str(Path(__file__).resolve().parents[2]/'Build~'/'capture'))
from windows_capture import WindowsCapture

root=Path(sys.argv[1])
pids=list(map(int,sys.argv[2:]))
names=['Pavel','Ivan','Alex','Max']
u=c.windll.user32
u.SetProcessDPIAware()
def locate(pid):
    windows=[]
    @c.WINFUNCTYPE(w.BOOL,w.HWND,w.LPARAM)
    def visit(hwnd,_):
        p=w.DWORD()
        u.GetWindowThreadProcessId(hwnd,c.byref(p))
        if p.value==pid and u.IsWindowVisible(hwnd):
            title=c.create_unicode_buffer(512)
            u.GetWindowTextW(hwnd,title,512)
            if 'Unity' in title.value and 'Beacon' in title.value:
                windows.append(hwnd)
        return True
    u.EnumWindows(visit,0)
    return windows[0] if windows else None

SAMPLES=4
CUT=180*SAMPLES
PREFAB=234*SAMPLES
END=345*SAMPLES
latest={}
previous={}
def start(j):
    hwnd=locate(pids[j])
    if not hwnd:raise RuntimeError('No editor window '+names[j])
    u.ShowWindow(hwnd,9)
    width,height=u.GetSystemMetrics(0),u.GetSystemMetrics(1)
    u.SetWindowPos(hwnd,0,max(0,width-1110)*(j%2),max(0,height-735)*(j//2),1100,675,0x14)
    cap=WindowsCapture(cursor_capture=False,window_hwnd=hwnd)
    @cap.event
    def on_frame_arrived(frame,control):
        latest[j]=(time.monotonic(),frame.frame_buffer.copy())
    @cap.event
    def on_closed():
        pass
    return cap,cap.start_free_threaded()

def save_view(j,index):
    # A Windows capture can still contain the last presented surface after Unity's repaint.
    # The cameras move on every step, so the active views should always produce new frames.
    path=root/names[j]/'frames'/f'{index}.jpg'
    deadline=time.monotonic()+2
    stamp=0
    while time.monotonic()<deadline:
        current,buffer=latest[j]
        if current==stamp:
            time.sleep(.005)
            continue
        stamp=current
        ok,jpg=cv2.imencode('.jpg',buffer,[cv2.IMWRITE_JPEG_QUALITY,96])
        if not ok: raise IOError(path)
        data=jpg.tobytes()
        if data==previous.get(j):
            continue
        path.write_bytes(data)
        previous[j]=data
        return
    raise RuntimeError(f'{names[j]} stopped repainting at frame {index}')

def wait(check,timeout=60):
    end=time.monotonic()+timeout
    while not check():
        if (root/'failed').exists() or time.monotonic()>end:
            raise RuntimeError(f'Check editor logs at frame {i}')
        time.sleep(.006)

i=-1
def marked(label,offset=0):
    return all((root/(n+str(label))).exists() for n in names[offset:])
wait(lambda:marked('ready'),180)
wait(lambda:all(map(locate,pids)),15)
caps=[start(j) for j in range(4)]
wait(lambda:len(latest)==4,20)
time.sleep(2)
try:
    (root/'fps.txt').write_text(str(15*SAMPLES),encoding='ascii')
    for i in range(END):
        first=int(i>=CUT)
        if i==CUT:
            (root/'lastHostFrame').touch()
            wait(lambda:(root/'cut').exists())
            if not locate(pids[0]): raise RuntimeError('Demo host gone')
            os.kill(pids[0],signal.SIGTERM)
            wait(lambda:marked('resumed',1))
        (root/f'go{i}').touch()
        wait(lambda:marked(i,first))
        tick=time.monotonic()+(.55 if i in (0,CUT,PREFAB) else .012)
        wait(lambda:all(latest[j][0]>tick for j in range(first,4)),15)
        for j in range(first,4):
            save_view(j,i)
        if i%120==0:print('Recorded',i,flush=True)
    wait(lambda:(root/'saved').exists())
    (root/'finish').touch()
finally:
    for cap,control in caps:
        if not control.is_finished():control.stop()
