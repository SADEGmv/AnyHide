"""Install-directory dialog for the wixl build, imported using standard MSI tables."""
import os
from pathlib import Path
import subprocess
import sys
import tempfile

msi=Path(sys.argv[1]).resolve()
def table(folder, name, columns, types, keys, rows):
    file=folder/(name+'.idt')
    with file.open('w',encoding='ascii',newline='') as f:
        for cells in [columns.split(),types.split(),[name,*keys.split()],*rows]:
            f.write('\t'.join(map(str,cells))+'\r\n')
    subprocess.run(['msibuild',str(msi),'-i',str(file)],check=True)

with tempfile.TemporaryDirectory() as work:
    d=Path(work)
    table(d,'Dialog','Dialog HCentering VCentering Width Height Attributes Title Control_First Control_Default Control_Cancel',
          's72 i2 i2 i2 i2 i4 L128 s50 S50 S50','Dialog',[
              ['InstallLocation',50,50,360,122,3,'AnyHide Setup','Location','Install','Cancel']])
    def control(name,kind,x,y,w,h,prop,text,next):
        return ['InstallLocation',name,kind,x,y,w,h,3,prop,text,next,'']
    table(d,'Control','Dialog_ Control Type X Y Width Height Attributes Property Text Control_Next Help',
          's72 s50 s20 i2 i2 i2 i2 i4 S50 L0 S50 L50','Dialog_ Control',[
              control('Label','Text',12,12,330,16,'','Choose where to install AnyHide.',''),
              control('Location','PathEdit',12,36,336,18,'INSTALLFOLDER','','Install'),
              control('Install','PushButton',219,89,61,17,'','Install','Cancel'),
              control('Cancel','PushButton',287,89,61,17,'','Cancel','Location')])
    table(d,'ControlEvent','Dialog_ Control_ Event Argument Condition Ordering','s72 s50 s50 l255 S255 I2',
          'Dialog_ Control_ Event Argument Condition',[
              ['InstallLocation','Install','SetTargetPath','INSTALLFOLDER','1',1],
              ['InstallLocation','Install','EndDialog','Return','1',2],
              ['InstallLocation','Cancel','EndDialog','Exit','1',1]])
    subprocess.run(['msibuild',str(msi),'-q',"UPDATE `InstallExecuteSequence` SET `Sequence` = 1501 WHERE `Action` = 'RemoveExistingProducts'"],check=True)
    subprocess.run(['msibuild',str(msi),'-q',"INSERT INTO `InstallUISequence` (`Action`,`Condition`,`Sequence`) VALUES ('InstallLocation','NOT Installed',1250)"],check=True)
    subprocess.run(['msibuild',str(msi),'-q',"UPDATE `Property` SET `Value` = 'INSTALLFOLDER;WIX_DOWNGRADE_DETECTED;WIX_UPGRADE_DETECTED' WHERE `Property` = 'SecureCustomProperties'"],check=True)
