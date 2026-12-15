"""Generate WiX source from the exact published file tree; stable component GUIDs enable upgrades."""
import argparse
import hashlib
from pathlib import Path
import uuid
import xml.etree.ElementTree as ET

UPGRADE = '18D3C62F-7C14-4CDA-90CC-06C2E8EBF7D6'
p = argparse.ArgumentParser()
p.add_argument('publish', type=Path)
p.add_argument('source', type=Path)
version_file = Path(__file__).resolve().parents[1] / "Directory.Build.props"
p.add_argument('--version', default=ET.parse(version_file).findtext("PropertyGroup/Version"))
p.add_argument('--wixl', action='store_true')
a = p.parse_args()
ns = 'http://schemas.microsoft.com/wix/2006/wi' if a.wixl else 'http://wixtoolset.org/schemas/v4/wxs'
root = ET.Element('Wix', xmlns=ns)
def add(node, tag, **attrs):
    return ET.SubElement(node, tag, attrs)
def ident(rel):
    return 'F'+hashlib.sha256(rel.encode()).hexdigest()[:26]
def guid(rel):
    return str(uuid.uuid5(uuid.UUID(UPGRADE),rel)).upper()
base = dict(Name='AnyHide', Manufacturer='AnyHide contributors', Version=a.version, UpgradeCode=UPGRADE, Language='1033')
if a.wixl:
    pkg=add(root,'Product',Id='*',**base)
    add(pkg,'Package',InstallerVersion='500',Compressed='yes',InstallScope='perMachine')
    add(pkg,'Media',Id='1',Cabinet='anyhide.cab',EmbedCab='yes')
    tree=add(pkg,'Directory',Id='TARGETDIR',Name='SourceDir')
    pf=add(tree,'Directory',Id='ProgramFiles64Folder')
    sm=add(tree,'Directory',Id='ProgramMenuFolder')
    add(tree,'Directory',Id='DesktopFolder')
else:
    pkg=add(root,'Package',Scope='perMachine',InstallerVersion='500',**base)
    add(pkg,'MediaTemplate',EmbedCab='yes',CompressionLevel='mszip')
    pf=add(pkg,'StandardDirectory',Id='ProgramFiles64Folder')
    sm=add(pkg,'StandardDirectory',Id='ProgramMenuFolder')
    add(pkg,'StandardDirectory',Id='DesktopFolder')
    ET.register_namespace('ui','http://wixtoolset.org/schemas/v4/wxs/ui')
    ET.SubElement(pkg,'{http://wixtoolset.org/schemas/v4/wxs/ui}WixUI',{'Id':'WixUI_InstallDir','InstallDirectory':'INSTALLFOLDER'})
    add(pkg,'WixVariable',Id='WixUILicenseRtf',Value=str((Path(__file__).parent/'License.rtf').resolve()))
add(pkg,'Property',Id='DESKTOP_SHORTCUT',Value='1',Secure='yes')
add(pkg,'Icon',Id='AnyHideIcon.exe',SourceFile=str((Path(__file__).parent.parent/'Desktop/AnyHide.ico').resolve()))
add(pkg,'Property',Id='ARPPRODUCTICON',Value='AnyHideIcon.exe')
add(pkg,'MajorUpgrade' ,DowngradeErrorMessage='A newer version of AnyHide is already installed.',**({} if a.wixl else {'Schedule':'afterInstallInitialize'}))
folder=add(pf,'Directory',Id='INSTALLFOLDER',Name='AnyHide')
feature=add(pkg,'Feature',Id='Main',Title='AnyHide',Level='1')
dirs={'.':folder}
import os
for path in sorted(a.publish.rglob('*')):
    rel=path.relative_to(a.publish).as_posix()
    parent=dirs[path.relative_to(a.publish).parent.as_posix()]
    if path.is_dir():
        dirs[rel]=add(parent,'Directory',Id='D'+ident(rel),Name=path.name)
        continue
    cid='C'+ident(rel)
    comp=add(parent,'Component',Id=cid,Guid=guid(rel),**({'Win64':'yes'} if a.wixl else {'Bitness':'always64'}))
    source=os.path.relpath(path) if a.wixl else str(path.resolve())
    file=add(comp,'File',Id=ident(rel),Name=path.name,Source=source,KeyPath='yes')
    if rel=='AnyHide.exe':
        add(file,'Shortcut',Id='StartAnyHide',Directory='ProgramMenuFolder',Name='AnyHide',Icon='AnyHideIcon.exe',Advertise='yes',WorkingDirectory='INSTALLFOLDER')
        for key,name,val in [
            ('Software\\Classes\\.Anyxh',None,'AnyHide.Archive'),
            ('Software\\Classes\\.Anyxh\\OpenWithProgids','AnyHide.Archive',''),
            ('Software\\Classes\\AnyHide.Archive',None,'AnyHide encrypted archive'),
            ('Software\\Classes\\AnyHide.Archive\\DefaultIcon',None,'"[#'+ident('Assets/Anyxh-file.ico')+']",0'),
            ('Software\\Classes\\AnyHide.Archive\\shell\\open\\command',None,'"[#'+ident(rel)+']" "%1"')]:
            add(comp,'RegistryValue',Root='HKLM',Key=key,Type='string',Value=val,**({'Name':name} if name else {}))
    add(feature,'ComponentRef',Id=cid)
desktop = add(folder, 'Component', Id='DesktopShortcutComponent', Guid=guid('desktop-shortcut'), **(
    {'Win64':'yes'} if a.wixl else {'Bitness':'always64','Condition':'DESKTOP_SHORTCUT = "1"'}))
if a.wixl:
    add(desktop,'Condition').text='DESKTOP_SHORTCUT = "1"'
add(desktop,'Shortcut',Id='DesktopAnyHide',Directory='DesktopFolder',Name='AnyHide',
    Target='[#'+ident('AnyHide.exe')+']',Icon='AnyHideIcon.exe',WorkingDirectory='INSTALLFOLDER')
add(desktop,'RegistryValue',Root='HKLM',Key=r'Software\AnyHide',Name='DesktopShortcut',
    Type='integer',Value='1',KeyPath='yes')
add(feature,'ComponentRef',Id='DesktopShortcutComponent')
if not (a.publish/'AnyHide.exe').exists(): raise SystemExit('Missing published Windows executable')
ET.indent(root)
ET.ElementTree(root).write(a.source,encoding='utf-8',xml_declaration=True)
