ECHO OFF

REM �R�}���h�����邩�`�F�b�N

SET CMDNAME=curl
curl --version
IF not %errorlevel%==0 goto ERROR

SET CMDNAME=unzip
unzip -h
IF not %errorlevel%==0 goto ERROR

SET TOOLPATH=%~dp0tools\

mkdir images
mkdir images\templates
mkdir tools

mkdir temp
cd temp

REM NDC���_�E�����[�h
curl https://euee.web.fc2.com/tool/NDC0A08.ZIP -fsLO
unzip -xo NDC0A08.ZIP
DEL NDC0A08.ZIP
copy NDC.exe %TOOLPATH%
DEL NDC.exe

REM HuDISK���_�E�����[�h
REM curl https://github.com/BouKiCHi/HuDisk/raw/master/HuDisk.exe -OL
REM (ASCII�������݉\��)
curl https://github.com/ho-ogino/HuDisk/raw/feature/write-ascii-mode/HuDisk.exe -OL
IF not %errorlevel%==0 goto ERROR
copy HuDisk.exe %TOOLPATH%
DEL HuDisk.exe

REM AILZ80ASM���_�E�����[�h
SET AILZNAME=AILZ80ASM.win-x64.v1.0.31.zip
curl https://github.com/AILight/AILZ80ASM/releases/download/v1.0.31/%AILZNAME% -OL
IF not %errorlevel%==0 goto ERROR
unzip -xo %AILZNAME%
copy AILZ80ASM.exe %TOOLPATH%
DEL AILZ80ASM.exe
DEL %AILZNAME%

REM (Old CP/M emulator cpm.exe is no longer downloaded; RunCPM is bundled
REM under tools\runcpm\ instead. See tools\runcpm\README.md.)

REM REM S-OS(X1)���_�E�����[�h
REM ��I�I�� images\templates\SOSPROG.D88 �ɒu�� (= slangbuild --emit disk ��
REM �Q�Ƃ��� pristine template�ALSX �� templates/ �p�^�[���Ɛ���)
curl http://www.retropc.net/ohishi/s-os/SWXCV110.zip -OL
unzip -xo SWXCV110.zip
REM AUTOEXEC.BAT��ǉ�
REN SWXCV110.d88 SOSPROG.D88
%TOOLPATH%HuDisk SOSPROG.D88 -a ..\env\S-OS\AUTOEXEC.BAT --ascii
copy SOSPROG.D88 ..\images\templates\
DEL SOSPROG.D88
DEL SWXCV110.zip

REM LSX-Dodgers�͓���t�H�[�}�b�g�̂��ߎ擾���ĉ��H���鎖���o���Ȃ�(NDC�ŃA�N�Z�X�s��)���ߑΉ����Ȃ�
REM �ǂ��������̂��c�c
REM curl https://github.com/tablacus/LSX-Dodgers/releases/download/1.55/ldsys155.zip -OL
REM unzip ldsys155.zip

REM ����DOS for MSX���_�E�����[�h
curl https://github.com/tablacus/dosformsx/releases/download/0.16/dosformsx_016.zip -OL
unzip -xo dosformsx_016.zip
REM AUTOEXEC.BAT��ǉ�
%TOOLPATH%NDC P dosformsx.dsk 0 ..\env\LSX-Dodgers\AUTOEXEC.BAT
copy dosformsx.dsk ..\images\
DEL dosformsx.dsk
DEL dos2formsx.dsk
DEL dosformsx_016.zip

REM MSX の ROM ディスク (slangbuild --emit romdisk) 用: Tablacus DISK ROM Lite と似非DOS for MSX (どちらも MIT)。
REM tools\romdisk\ に置く (リポジトリには入れない)。版を変えるときは SHA-256 も一緒に変える
IF NOT EXIST ..\tools\romdisk mkdir ..\tools\romdisk
curl -fsSL https://github.com/tablacus/TablacusDiskRomLite/releases/download/0.7.4.6/TablacusDiskRomLite_0_7_4_6.zip -o drl.zip
certutil -hashfile drl.zip SHA256 | findstr /i "52010f00509a2de7dd09763a430536f73d67b022811836cc713efd8f53a87f3d" >NUL
IF ERRORLEVEL 1 GOTO HASHERROR
unzip -xo drl.zip DISKROM64K.BIN DISKROM64K32.BIN td24kb.dsk -d ..\tools\romdisk
curl -fsSL https://github.com/tablacus/dosformsx/releases/download/0.27/dosformsx_027.zip -o dfm.zip
certutil -hashfile dfm.zip SHA256 | findstr /i "a803dfc203a487b7b12ac6a678e55502771d0d2a2e5fb961097c84b4a18f284d" >NUL
IF ERRORLEVEL 1 GOTO HASHERROR
unzip -xo dfm.zip dosformsx.dsk -d ..\tools\romdisk
curl -fsSL https://raw.githubusercontent.com/tablacus/TablacusDiskRomLite/53672d42c434b545649ccef818499d9ee781fbdd/LICENSE -o ..\tools\romdisk\LICENSE-TablacusDiskRomLite.txt
certutil -hashfile ..\tools\romdisk\LICENSE-TablacusDiskRomLite.txt SHA256 | findstr /i "bbfe1e24d1785b3588592389ca2c5820e9a969e7fc5d096b6e0cf3859cfb59b4" >NUL
IF ERRORLEVEL 1 GOTO HASHERROR
curl -fsSL https://raw.githubusercontent.com/tablacus/dosformsx/b347c89a249d482d50d471260b877e69469a0e26/LICENSE -o ..\tools\romdisk\LICENSE-dosformsx.txt
certutil -hashfile ..\tools\romdisk\LICENSE-dosformsx.txt SHA256 | findstr /i "a5656d6364c84476a6a95ebc98f4c26801ae56a81419a3f59ab43af1e373c351" >NUL
IF ERRORLEVEL 1 GOTO HASHERROR
DEL drl.zip
DEL dfm.zip

cd ..
rmdir temp /q

EXIT /B

:HASHERROR
ECHO --------------------------------------------
ECHO Error! SHA-256 mismatch (ROM disk tools)
PAUSE
cd ..
EXIT /B 1

:ERROR
ECHO             _________________
ECHO --------------------------------------------
ECHO Error! %CMDNAME%���C���X�g�[������Ă��܂���
ECHO 
PAUSE
