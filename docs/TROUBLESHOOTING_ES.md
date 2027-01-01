# Guía de Solución de Problemas — USBAnywhere Server

🌐 **Idioma / Language:** [English](TROUBLESHOOTING.md) | **Español**

---

## Problemas Comunes

### 1. La aplicación no se inicia

**Soluciones**:
1. Clic derecho en `USBAnywhere-Server.exe` → **Ejecutar como administrador**.
2. Revisar el Visor de eventos de Windows o la carpeta `%AppData%\USBAnywhere-Server\logs` (o `logs\` en modo Portable).

---

### 2. Falla la instalación de controladores

**Soluciones**:
1. Reiniciar Windows si hay actualizaciones pendientes del sistema operativo.
2. Instalación manual: ejecuta `USBAnywhere-Server.exe --install-vbox-drivers` desde una consola de Administrador.

---

### 3. El cliente no detecta ni se conecta al servidor

**Soluciones**:
1. Abrir **⚙️ Configuración** en USBAnywhere Server y pulsar **🛡️ Configurar Firewall** para habilitar los puertos TCP 3240 (USB/IP) y UDP 3241 (Auto-Descubrimiento).
2. O ejecutar en PowerShell como Administrador:
   ```powershell
   New-NetFirewallRule -DisplayName "USBAnywhere Server (TCP 3240)" -Direction Inbound -Protocol TCP -LocalPort 3240 -Action Allow
   New-NetFirewallRule -DisplayName "USBAnywhere Discovery (UDP 3241)" -Direction Inbound -Protocol UDP -LocalPort 3241 -Action Allow
   ```
3. Verificar que el dispositivo aparezca en estado `Compartido` en la interfaz.

---

### 4. `dotnet test` finaliza con error `0xC0000142` (`STATUS_DLL_INIT_FAILED`)

**Síntomas**:
La ejecución de `dotnet test` se anula inmediatamente con el mensaje `El proceso del host de prueba finalizó con el siguiente error` sin ejecutar casos de prueba, y `testhost.exe` devuelve el código de salida `-1073741502` (`0xC0000142`).

**Causa**:
El Control de Integridad Obligatorio de Windows (MIC) o restricciones NTFS heredadas (`Nivel de Integridad Bajo` o reglas `Deny` residuales) impiden al cargador PE de Windows inicializar las DLLs de ejecución en el directorio de pruebas.

**Soluciones**:
1. Purgar cualquier regla de denegación (`Deny`) residual en el directorio del proyecto:
   ```cmd
   icacls <directorio_proyecto> /remove:d Todos /t /c
   ```
2. Restablecer el nivel de integridad del directorio a `Medio` (`Medium`):
   ```cmd
   icacls <directorio_proyecto> /setintegritylevel (OI)(CI)M /t /c
   ```
3. Limpiar cachés de compilación y reejecutar las pruebas:
   ```powershell
   dotnet clean
   dotnet test
   ```

---

### 5. TCP `3241` devuelve `DENIED` (Lista blanca de IPs o Control Token)

**Síntomas**:
Los clientes remotos reciben `{"status": "DENIED"}` o un listado vacío al consultar TCP `3241`.

**Soluciones**:
1. En Linux/macOS, revisa la política activa:
   ```bash
   sudo usbanywhere-ctl policy show
   ```
2. Añade la IP del cliente (`sudo usbanywhere-ctl policy allow-ip <ip-cliente>`) o limpia el token (`sudo usbanywhere-ctl policy clear-token`).
3. En Windows Server, comprueba la lista blanca de IPs en **⚙️ Ajustes** (`DiscoveryResponderService`).

---

### 6. Un disco SSD externo falla al conectarse (driver `uas`)

**Síntomas**:
Unidades SSD externas asociadas en Linux al driver `uas` (USB Attached SCSI) fallan al enumerarse en remoto.

**Soluciones**:
- `usbanywhere-ctl` y `USBIPServer.swift` detectan unidades `uas` y muestran aviso previo. Usar modo `usb-storage` estándar (`usb-storage.quirks=<vid>:<pid>:u`) mejora la compatibilidad por USB/IP.

---

### 7. Dispositivo Linux bloqueado tras desconexión (`SDEV_ST_ERROR`)

**Soluciones**:
1. Ejecuta `sudo usbanywhere-ctl doctor` para comprobar módulos (`usbip_core`, `usbip_host`) y estado del bus.
2. Reinicia el demonio (`sudo usbanywhere-ctl restart`) o aplica los parches `patches/rpi-dwc-usbip-host/` en Raspberry Pi / SBCs ARM.

---

### 8. Un dispositivo no conecta mientras otro programa comparte USB

**Causa**:
VirtualHere, USB Network Gate, FlexiHub, USB Redirector o `usbipd-win` pueden quedarse con un dispositivo, incluso en segundo plano como servicio de Windows.

**Soluciones**:
1. Mira el registro de actividad: USBAnywhere Server y el cliente USBAnywhere indican ahí el programa si lo encuentran abierto.
2. Ciérralo, o detén su servicio en `services.msc`; después desenchufa y vuelve a enchufar el dispositivo y compártelo de nuevo.

---

## Soporte y Comunidad

- [Incidencias en GitHub (Issues)](https://github.com/oscarlosu-lab/USBAnywhere-Server/issues)
- [Repositorio del Cliente USBAnywhere](https://github.com/oscarlosu-lab/USBAnywhere)
- [Comunidad oficial en Reddit](https://reddit.com/r/UsbAnywhere)

## 🩺 Exportar Logs de Diagnóstico en 1 Clic

- **Servidor Windows**: Pulsa **`🩺 Exportar log`** en la barra de Registro de Actividad (o elige Sí en **`🔍 Diagnóstico`**) para guardar un `.zip` redactado (`summary.txt`, `ui_activity.log`, `usbipd_list.txt` y `.log` recientes) y mostrarlo en el Explorador.
- **Servidor macOS**: Pulsa **`Export`** en *Live Server Activity* o ejecuta `usbanywhere-server-mac export-logs`.
- **Linux (`usbanywhere-ctl`)**: Ejecuta `usbanywhere-ctl export-logs` (o pulsa `[e]` en el dashboard interactivo).
