# USBAnywhere Server - Manual de Usuario

🌐 **Idioma:** [English](USAGE_EN.md) | Español

## Tabla de Contenidos

1. [Introducción](#introducción)
2. [Instalación](#instalación)
3. [Primer Arranque](#primer-arranque)
4. [Compartir Dispositivos USB](#compartir-dispositivos-usb)
5. [Conectar desde Cliente](#conectar-desde-cliente)
6. [Solución de Problemas](#solución-de-problemas)
7. [Desinstalación](#desinstalación)

---

## Introducción

**USBAnywhere Server** te permite compartir dispositivos USB conectados a tu PC Windows a través de la red local. Otros ordenadores con **[USBAnywhere Client](https://github.com/oscarlosu-lab/USBAnywhere)** pueden conectarse a estos dispositivos como si estuvieran enchufados directamente.

### Casos de Uso

- **Impresoras 3D y Grabadoras Láser**: Controla tu máquina desde cualquier PC de la red
- **Dongles de Licencia**: Comparte llaves USB de software
- **Escáneres y Webcams**: Úsalos desde cualquier estación de trabajo
- **Placas de Desarrollo y Serial/UART (CH340, Arduino, ESP32)**: Programa y depura remotamente

---

## Instalación

### Requisitos
- Windows 10/11 (64-bit)
- Permisos de Administrador
- Conexión de red local (Puerto TCP 3240)

### Pasos

1. Descarga la última versión desde [GitHub Releases](https://github.com/oscarlosu-lab/USBAnywhere-Server/releases/latest)
2. Ejecuta el instalador `USBAnywhere-Server_Setup_v3.5.7.exe` o extrae el archivo `USBAnywhere-Server-v3.5.7-x64-Portable.zip`

---

## Primer Arranque

1. Ejecuta `USBAnywhere-Server.exe` (solicitará permisos de Administrador automáticamente)
2. Si `usbipd-win` no está instalado, la aplicación lo detectará y lo instalará automáticamente desde el paquete MSI incluido.

---

## Compartir Dispositivos USB

### Compartir un Dispositivo o Compartir Todo

1. Haz clic en **📤 Compartir** junto al dispositivo que quieras exportar, o pulsa **⚡ Compartir Todo** en la barra superior para compartir todos los periféricos compatibles con un solo clic.
2. El estado cambiará a `Shared` (o `Attached` cuando un cliente esté conectado).
3. Haz clic en la insignia verde **IP** (`IP: x.x.x.x:3240`) de la cabecera para copiar la IP del servidor al portapapeles.

### Dejar de Compartir

1. Haz clic en **🚫 Detener** en el dispositivo compartido para devolverlo al uso exclusivo local.

---

## Conectar desde Cliente

### Usando USBAnywhere Client (Recomendado)

1. Descarga **[USBAnywhere Client](https://github.com/oscarlosu-lab/USBAnywhere/releases/latest)** (o pulsa **🔗 Cliente USBAnywhere** en la barra superior)
2. Pega la dirección IP de tu servidor
3. Haz clic en **Escanear** y conéctate a tus dispositivos USB.

---

## Solución de Problemas

Consulta la [Guía de Solución de Problemas](TROUBLESHOOTING_ES.md) o entra en **⚙️ Ajustes → 🛡️ Configure Firewall** para abrir el puerto TCP 3240 en el Firewall de Windows.

---

## Desinstalación

1. Abre **USBAnywhere Server**
2. Haz clic en **🗑️ Desinstalar Driver** si deseas eliminar también el controlador `usbipd-win`
3. Desinstala **USBAnywhere Server** desde Configuración de Windows (o borra la carpeta si usas la versión Portable).

## Seguridad, Emparejamiento y Compatibilidad (`v3.5.0`)

- **Emparejamiento 6 Dígitos y Túnel TLS 1.3 (`TCP 3243`)**: `PairingService` y `TlsTunnelService` generan códigos de un solo uso (TTL 5 min, bloqueo tras 5 fallos), anuncian huella SHA-256 y acotan puertos `3240, 3241, 3243` mediante `BindAddress`.
- **Sincronización tras Suspensión, `[Rev:XXXX]` y Aislamiento WTS**: Re-sincroniza periféricos al reanudar Windows, muestra columna `Rev` en la UI y respeta el aislamiento de sesión WTS.
- **Lista Blanca de IPs**: Cuando está activa, `DiscoveryResponderService` valida la IP cliente también en las consultas de inventario por TCP `3241`.
- **API de Control Linux/macOS y MCP (`usbanywhere-ctl`, `usbanywhere-mcp.py`)**: Incluye `pair --json`, `tls-tunnel`, `allowed_ips`, `control_token` HMAC, guardia loopback para `PAIR_CREATE` y avisos `uas`.

## Mantenimiento del Servidor Linux (`v3.5.7`)

- **Actualizar en un comando**: `sudo usbanywhere-ctl update` busca en GitHub una versión más nueva del servidor, verifica el script de instalación y lo aplica tras confirmar `[y/N]` (`--check` solo informa; `--force` reinstala servicios y reglas).
- **Arch / Manjaro**: El instalador ya no hace actualizaciones parciales (`pacman -Sy`); usa una actualización completa (`pacman -Syu`) para evitar romper librerías del sistema.
- **systemd**: La unidad del servicio se recupera limpiamente tras reinicios o fallos (`systemctl restart`).
- **Steam Controller / dongles Valve (`28de`)**: Antes del bind, el servidor libera las interfaces del driver `hid-steam` y reinicia el dispositivo para que salga del *lizard mode* al conectarlo en el cliente.
