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
2. Ejecuta el instalador `USBAnywhere-Server_Setup_v4.0.1.exe` o extrae el archivo `USBAnywhere-Server-v4.0.1-x64-Portable.zip`

---

## Primer Arranque

1. Ejecuta `USBAnywhere-Server.exe` (solicitará permisos de Administrador automáticamente)
2. Si los drivers firmados de captura USB aún no están instalados, la aplicación los instalará automáticamente (y ofrecerá sustituir `usbipd-win` si estuviera instalado).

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
2. Haz clic en **🗑️ Desinstalar Driver** si deseas eliminar también el servicio del driver de captura USB
3. Desinstala **USBAnywhere Server** desde Configuración de Windows (o borra la carpeta si usas la versión Portable).

## Seguridad, Emparejamiento y Compatibilidad (`v4.0.0`)

- **Emparejamiento 6 Dígitos y Túnel TLS 1.3 (`TCP 3243`)**: `PairingService` y `TlsTunnelService` generan códigos de un solo uso (TTL 5 min, bloqueo tras 5 fallos), anuncian huella SHA-256 y acotan puertos `3240, 3241, 3243` mediante `BindAddress`.
- **Sincronización tras Suspensión, `[Rev:XXXX]` y Aislamiento WTS**: Re-sincroniza periféricos al reanudar Windows, muestra columna `Rev` en la UI y respeta el aislamiento de sesión WTS.
- **Lista Blanca de IPs**: Cuando está activa, `DiscoveryResponderService` valida la IP cliente también en las consultas de inventario por TCP `3241`.
- **API de Control Linux/macOS y MCP (`usbanywhere-ctl`, `usbanywhere-mcp.py`)**: Incluye `pair --json`, `tls-tunnel`, `allowed_ips`, `control_token` HMAC, guardia loopback para `PAIR_CREATE` y avisos `uas`.

## Mantenimiento del Servidor Linux (`v4.0.0`)

- **Actualizar en un comando**: `sudo usbanywhere-ctl update` busca en GitHub una versión más nueva del servidor, verifica el script de instalación y lo aplica tras confirmar `[y/N]` (`--check` solo informa; `--force` reinstala servicios y reglas).
- **Arch / Manjaro**: El instalador ya no hace actualizaciones parciales (`pacman -Sy`); usa una actualización completa (`pacman -Syu`) para evitar romper librerías del sistema.
- **systemd**: La unidad del servicio se recupera limpiamente tras reinicios o fallos (`systemctl restart`).
- **Steam Controller / dongles Valve (`28de`)**: Antes del bind, el servidor libera las interfaces del driver `hid-steam` y reinicia el dispositivo para que salga del *lizard mode* al conectarlo en el cliente.

## Puerto TCP USB/IP Personalizado

- **Servidor Windows**: abre **Ajustes** → **Puerto TCP USB/IP** para elegir un puerto de escucha personalizado (por defecto `3240`). El servidor integrado escucha directamente en el puerto configurado y actualiza automáticamente las reglas del Firewall de Windows Defender manteniendo descubrimiento/control en el puerto `3241`.
- **Servidor Linux**: ejecuta `sudo usbanywhere-ctl policy port <puerto>` y reinicia el servicio para que `usbipd` escuche en el puerto configurado (el plano de control sigue en `3241`).
- **Clientes**: conéctate usando `host:port` o `[ipv6]:port` (por ejemplo, `usb-host.local:8000` o `198.51.100.10:8000`).

## Uso multiusuario y equipos compartidos

Para oficinas o laboratorios compartidos (por ejemplo, dongles USB de licencia usados por varios equipos):

- **Modo estricto solo compartidos**: activa **Exponer solo dispositivos compartidos explícitamente** en **Ajustes** del servidor Windows, o ejecuta `usbanywhere-ctl policy only-shared on` en Linux (`off` para reactivar el enlace bajo demanda). Los clientes solo verán los dispositivos compartidos manualmente y se bloqueará el `BIND` bajo demanda sobre el resto de puertos.
- **Alias compartidos en el servidor**: haz clic derecho en un dispositivo del servidor Windows → **Establecer alias...**, o ejecuta `usbanywhere-ctl policy nickname <vid:pid:serial|bus:busid|vid:pid> "<Etiqueta>"` en Linux (`--clear` para eliminar). Se indexan por `VID:PID:Serial` cuando el dispositivo tiene serie USB real (con fallback a `bus:<busid>` / `VID:PID`) y se envían automáticamente a todos los clientes.
- **Visibilidad de ocupación y Solicitar liberación**: los dispositivos usados por otro puesto muestran el nombre del equipo y el tiempo de sesión. Los clientes pueden enviar un aviso de **Solicitar liberación** para que el usuario activo pueda desconectar y ceder el dispositivo en un clic.

## 📸 Capturas Reales (v4.0.0)

| Servidor Windows (Oscuro) | Servidor Windows (Claro) |
|---|---|
| ![USBAnywhere Server v4.0.0 Dark](assets/captures/capture_01_server_dark.png) | ![USBAnywhere Server v4.0.0 Light](assets/captures/capture_02_server_light.png) |

> **Novedades clave en v4.0.0**: Controladores nativos VBoxUSB 7.2.24, túnel TLS con lista blanca de IPs, generación resiliente de certificados SAN (#20), binario universal para macOS, 15 idiomas y diagnóstico en 1 clic sin fugas.

