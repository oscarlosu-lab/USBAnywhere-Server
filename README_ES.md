# 🌐 USBAnywhere Server — Servidor USB/IP para Escritorio (Windows & macOS)

🌐 **Language / Idioma:** [English](README.md) | **Español**

**v4.0.0** | [🌍 Sitio Web Oficial](https://oscarlosu-lab.github.io/USBAnywhere/) | [📦 Releases y Descargas](https://github.com/oscarlosu-lab/USBAnywhere-Server/releases/latest) | [🔗 Cliente USBAnywhere](https://github.com/oscarlosu-lab/USBAnywhere) | [📱 USBAnywhere Android](https://github.com/oscarlosu-lab/USBAnywhere-Android) | [💬 Comunidad Reddit](https://www.reddit.com/r/UsbAnywhere/) | [📖 Manual Windows](docs/USAGE_ES.md) | [🍎 Manual macOS](docs/USAGE_MACOS_ES.md) | [🛠️ Solución de Problemas](docs/TROUBLESHOOTING_ES.md)

> [!CAUTION]
> **Aviso de Seguridad — Solo Descargas Oficiales:** Las versiones oficiales se distribuyen **exclusivamente** a través de [oscarlosu-lab/USBAnywhere/releases](https://github.com/oscarlosu-lab/USBAnywhere/releases), [oscarlosu-lab/USBAnywhere-Server/releases](https://github.com/oscarlosu-lab/USBAnywhere-Server/releases), [oscarlosu-lab/USBAnywhere-Android/releases](https://github.com/oscarlosu-lab/USBAnywhere-Android/releases), [oscarlosu-lab/USBAnywhere-Downloads](https://github.com/oscarlosu-lab/USBAnywhere-Downloads) y [oscarlosu-lab/SnakeUSBIP/releases](https://github.com/oscarlosu-lab/SnakeUSBIP/releases). **No** descargues archivos desde espejos de terceros ni clones de suplantación (como `kingakov2908/USBAnywhere`, `kingakov2908.github.io`, `Sabinsuborderhyperoartia354/USBAnywhere-Android` o `sabinsuborderhyperoartia354.github.io`). Verifica siempre las sumas SHA-256.

**Comparte periféricos USB locales desde PCs Windows y Apple Macs a través de tu red doméstica o VPN.**

Una suite de servidor de escritorio unificada que combina:
- **Windows**: Servidor gráfico moderno en .NET 9.0 (WPF) con servidor USB/IP nativo integrado sobre los drivers firmados de kernel VBoxUSB sin modificar (cero software de terceros en espacio de usuario).
- **macOS**: Demonio nativo y CLI en Swift con IOKit en espacio de usuario, con binarios universales (Apple Silicon M1/M2/M3/M4 e Intel).

Parte del **[Ecosistema de Código Abierto USBAnywhere v3.0+](https://github.com/oscarlosu-lab/USBAnywhere)**.

[![CI Build & Tests](https://github.com/oscarlosu-lab/USBAnywhere-Server/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/oscarlosu-lab/USBAnywhere-Server/actions/workflows/ci.yml)
[![CodeQL SAST](https://github.com/oscarlosu-lab/USBAnywhere-Server/actions/workflows/codeql.yml/badge.svg?branch=main)](https://github.com/oscarlosu-lab/USBAnywhere-Server/actions/workflows/codeql.yml)
[![Gitleaks Secret Scan](https://github.com/oscarlosu-lab/USBAnywhere-Server/actions/workflows/security.yml/badge.svg?branch=main)](https://github.com/oscarlosu-lab/USBAnywhere-Server/actions/workflows/security.yml)
[![macOS Universal Build](https://github.com/oscarlosu-lab/USBAnywhere-Server/actions/workflows/release-mac.yml/badge.svg?branch=main)](https://github.com/oscarlosu-lab/USBAnywhere-Server/actions/workflows/release-mac.yml)
[![Latest Release](https://img.shields.io/github/v/release/oscarlosu-lab/USBAnywhere-Server?style=flat-square&logo=github&color=0ea5e9)](https://github.com/oscarlosu-lab/USBAnywhere-Server/releases/latest)
[![Suite Downloads](https://img.shields.io/endpoint?url=https://raw.githubusercontent.com/oscarlosu-lab/oscarlosu-lab/main/badges/usbanywhere-suite.json&style=flat-square&logo=github&label=Descargas%20Suite)](https://github.com/oscarlosu-lab/USBAnywhere/releases)
[![Server Downloads](https://img.shields.io/github/downloads/oscarlosu-lab/USBAnywhere-Server/total?style=flat-square&logo=github&color=blue&label=Descargas%20Servidor)](https://github.com/oscarlosu-lab/USBAnywhere-Server/releases)
[![Mirror Downloads](https://img.shields.io/github/downloads/oscarlosu-lab/USBAnywhere-Downloads/total?style=flat-square&logo=github&color=0ea5e9&label=Descargas%20Mirror)](https://github.com/oscarlosu-lab/USBAnywhere-Downloads/releases)
[![Last Commit](https://img.shields.io/github/last-commit/oscarlosu-lab/USBAnywhere-Server?style=flat-square&color=10b981)](https://github.com/oscarlosu-lab/USBAnywhere-Server/commits/main)
[![Security Policy](https://img.shields.io/badge/Security-Policy-10b981?style=flat-square&logo=shield&logoColor=white)](SECURITY.md)
[![SHA-256 Verified](https://img.shields.io/badge/Checksums-SHA--256%20Verified-14b8a6?style=flat-square)](https://github.com/oscarlosu-lab/USBAnywhere-Server/releases/latest)
[![GitHub Stars](https://img.shields.io/github/stars/oscarlosu-lab/USBAnywhere-Server?style=flat-square&logo=github&color=yellow)](https://github.com/oscarlosu-lab/USBAnywhere-Server/stargazers)
[![License](https://img.shields.io/badge/License-GPLv3-blue.svg?style=flat-square)](https://www.gnu.org/licenses/gpl-3.0)
[![Platform Windows](https://img.shields.io/badge/platform-Windows%2010%2F11%20(x64)-lightgrey?style=flat-square&logo=windows)](https://github.com/oscarlosu-lab/USBAnywhere-Server)
[![Platform macOS](https://img.shields.io/badge/platform-macOS%20(Apple%20Silicon%20%2F%20Intel)-lightgrey?style=flat-square&logo=apple)](docs/USAGE_MACOS_ES.md)
[![Website](https://img.shields.io/badge/Website-USBAnywhere-06B6D4?style=flat-square&logo=googlechrome&logoColor=white)](https://oscarlosu-lab.github.io/USBAnywhere/)
[![Reddit Community](https://img.shields.io/badge/Reddit-r%2FUsbAnywhere-FF4500?style=flat-square&logo=reddit&logoColor=white)](https://www.reddit.com/r/UsbAnywhere/)
[![Ko-fi](https://img.shields.io/badge/Ko--fi-Support%20Project-FF5E5B?style=flat-square&logo=ko-fi&logoColor=white)](https://ko-fi.com/oscarlosu)

> **¿Necesitas el Cliente en su lugar?** Instala **[USBAnywhere](https://github.com/oscarlosu-lab/USBAnywhere)** en el equipo Windows/Linux donde quieras *usar* el dispositivo USB remoto. (Los hosts Linux/Raspberry Pi usan `scripts/install-server.sh` desde ese repositorio; `USBAnywhere-Server` es solo para equipos anfitriones **Windows y macOS**, y `SnakeUSBIP` es la rama de pruebas en migración hacia **USBAnywhere**, el producto final recomendado.)

---

## 🆕 Novedades en v4.0.0

- 🔍 **Detección Universal de 6 Capas (Nombre, `Rev` y Clase USB-IF)**: Resolución independiente del idioma de Windows mediante SetupAPI (`FriendlyName`, drivers `oem*.inf`, `iProduct` con fallback `&MI_xx`), registro Joystick OEM, base offline `usb.ids` + `usb.ids.extra` empaquetada en el servidor y códigos USB-IF `CompatibleIds` (`275/275` tests .NET).
- 💡 **Iconos y `Rev` Precisos**: Extracción de `REV_xxxx` desde `HardwareIds`, corrección de controladoras RGB/LED (`AURA LED Controller`) para que no salgan como mandos, y detección exacta de teclados, micrófonos, cámaras y pantallas.
- 🍎 **Binario Universal macOS (`arm64` + `x86_64`)**: Compilación Swift universal estable en `macos-15-intel`.

## 🆕 Novedades en v3.7.0

- 🔌 **Puerto TCP USB/IP Personalizado (`#45`)**: Configura un puerto TCP personalizado en Ajustes del servidor Windows (reenvío transparente + reglas de firewall automáticas) o con `usbanywhere-ctl policy port <puerto>` en Linux manteniendo control/descubrimiento en `3241`.
- 👥 **Multiusuario y Equipos Compartidos (`#44`)**: Modo estricto solo compartidos (`OnlyExposeSharedDevices` / `policy only-shared`), alias en servidor por `VID:PID:Serial` / `bus:<busid>` / `VID:PID`, visibilidad de ocupante y flujo **Solicitar liberación** en Windows Server, Linux `usbanywhere-ctl` y los 15 idiomas.
- 🍎 **Endurecimiento macOS Swift y TLS**: Cuotas URB por endpoint (`32`), escritor TCP acotado desacoplado (`256`), `selectAlternateInterface` endurecido con abort síncrono y re-indexado garantizado, tolerancia a stalls HID `SET_IDLE`/`SET_PROTOCOL`, metadatos Bonjour `audio=1` y TCP keep-alive + `AllowRenegotiation = false` en `TlsTunnelService` (`216/216` tests .NET).

## 🆕 Novedades en v3.6.1

- 🍎 **Paridad `IOUSBHost` y Diagnósticos en macOS**: Polling ajustado por `bInterval`, aborto síncrono y drenaje de 30s al desconectar, toma de control de sesiones obsoletas y `hardware_fingerprint.json` anónimo en los paquetes de `DiagnosticsExporter`.
- 🐧 **Endurecimiento de Drivers y Serie en Linux**: Protección `no_prebind_reset` para dongles/mandos sensibles, lectura de serie vía sysfs y restauración automática de drivers al desvincular.
- 🔐 **Interfaz macOS en 15 Idiomas y Rate-Limit de Control**: Localización completa en 15 idiomas con soporte RTL, limitación de tasa en TCP `3241`, limpieza de firewall y `System.Management` `10.0.16`.

## 🆕 Novedades en v3.5.8

- 🌍 **Interfaz en 15 idiomas**: el servidor Windows incluye `es`, `en`, `zh-CN`, `ja`, `ko`, `de`, `fr`, `pt`, `hi`, `ar` (RTL), `ru`, `it`, `id`, `tr` y `pl` con autodetección del idioma del sistema y botón **Inglés ↔ Sistema**.
- 🏷️ **Mejores nombres de dispositivos**: base de datos USB extra y fallback de descriptores `iManufacturer`/`iProduct` cuando un `VID:PID` no aparece en `usb.ids`.
- 🛡️ **Hardening y paridad**: `usbanywhere-ctl` `v3.6.8`, `SHA256SUMS.txt` en LF, timeouts en tests y política de seguridad en español (`SECURITY_ES.md`).

## 🆕 Novedades en v3.5.7

- 🍎 **Robustez del transporte `IOUSBHost` en macOS**: `TCP_NODELAY` en los sockets USB/IP para menor latencia de entrada, guarda de excepciones Objective-C (`MacObjCGuard`) para que una excepción de IOKit no tumbe el daemon, y gestión de inactividad basada en keepalive que libera el hardware capturado cuando el cliente desaparece de verdad.
- 🐧 **Mantenimiento del servidor Linux (`usbanywhere-ctl update`)**: Nuevo actualizador en un comando; el instalador ya no hace actualizaciones parciales en Arch/Manjaro (`pacman -Syu`), la unidad systemd se recupera limpiamente al reiniciar y los Steam Controller / dongles Valve (`28de`) se liberan de `hid-steam` antes del bind.

## 🆕 Novedades en v3.5.6

- 🩺 **Exportación de Logs de Diagnóstico en 1 Clic (Windows, macOS y Linux)**:
  - **GUI Windows**: Botón **`🩺 Exportar log`** en el panel de actividad (y desde `🔍 Diagnóstico`) para generar un `.zip` redactado (`summary.txt`, `ui_activity.log`, `usbipd_list.txt` y `.log` recientes), abrir el Explorador con el archivo seleccionado y abrir GitHub Issues opcionalmente.
  - **macOS Server**: Botón **`Export`** en *Live Server Activity* o `usbanywhere-server-mac export-logs`.
  - **CLI Linux (`usbanywhere-ctl v3.6.5`)**: `usbanywhere-ctl export-logs` u opción `[e]` en el dashboard interactivo.

## 🆕 Novedades en v3.5.4

- 🍎 **Transporte USB Real `IOUSBHost` en macOS y Endurecimiento de Concurrencia (`#14`)**: Conectado `IOUSBHostSession` en `URBHandler`, rechazo de `OP_REP_IMPORT` si falla `deviceCapture`, colas serie FIFO por `(endpoint, direction)` (`EndpointQueuePool`), pipes IN con `completionTimeout: 0` abortables vía `IOUSBHostPipe.__abort(with: .synchronous)`, `actualLength` OUT y ZLP (`nil`), `RET_UNLINK` atómico (`-104`/`0`), `clearStall()` y `SO_KEEPALIVE` + cierre limpio en `EAGAIN`.
- 🙏 **Créditos**: Gracias a **[@wxz2672554287](https://github.com/wxz2672554287)** por diagnosticar y aportar el fix inicial del transporte macOS `IOUSBHostSession` y keepalive `EAGAIN` (`#14`).

## 🆕 Novedades en v3.5.3

- 🎮 **Nombres Reales OEM de Mandos y Simuladores (`GameControllerNameService`)**: Resuelve nombres reales de volantes, pedales, aceleradores y HOTAS desde el registro Joystick OEM de Windows en lugar de `USB Input Device`, junto con iconos para `CAMMUS`, `Moza`, `Thrustmaster`, `Fanatec`, `VKB`, `VIRPIL` y `WinWing`.
- 🔧 **Detección Estricta de `usbipd-win` en Modo Portable (`DriverInstaller`, `UsbipdService`)**: Verifica la subclave `Devices` del registro para ofrecer la instalación del driver antes de consultar dispositivos USB.
- 🙏 **Créditos**: Gracias a **[@drowhunter](https://github.com/drowhunter)** por las mejoras de nombres OEM de simuladores/joysticks y detección del driver portable.

## 🆕 Novedades en v3.5.2

- ⚡ **Arranque Instantáneo (`asInvoker`) y Elevación Bajo Demanda**: Abre al instante como usuario estándar sin bloquearse esperando UAC al iniciar (`runascurrentuser` tras instalar). Las acciones privilegiadas (`usbipd` bind/unbind, reglas de firewall en un solo lote `netsh -f` e instalación de driver MSI) solicitan elevación solo cuando hace falta.
- 🛡️ **Badge Interactivo Admin/Usuario**: Muestra un badge ámbar `USUARIO` en modo estándar que permite reiniciar con privilegios de Administrador en un solo clic.

## 🆕 Novedades en v3.5.1

- 🏷️ **Versión Real en Tiempo de Ejecución**: Corregido el log de arranque y la cabecera para mostrar la versión real del ensamblado.
- 🌐 **Instalador Windows Bilingüe (`#27`)**: Añadidos `[CustomMessages]` en inglés y español para las tareas y accesos directos de desinstalación en `USBAnywhere-Server.iss`.
- 🍎 **Paridad de Versión macOS**: Sincronizadas las cadenas de versión de la UI Swift, metadatos Bonjour TXT y registros Avahi a `v3.5.1`.

## 🆕 Novedades en v3.5.0
- 🔐 **Emparejamiento 6 dígitos y Túnel TLS 1.3 Opcional (`PairingService`, `TlsTunnelService`)** - Códigos de un solo uso (TTL 5 min), filtro `BindAddress` en TCP/UDP/Firewall (`3240, 3241, 3243`), fingerprint TLS SHA-256 y columna `Rev` (`[Rev:XXXX]`).
- 🪟 **Sincronización tras Suspensión y Aislamiento Multi-Sesión (`PowerModes.Resume`, `SessionIsolationService`)**.
- 🍎 **macOS `IOUSBHost` Real y Micrófono Virtual UAC1 (`IOUSBHostSession`, `VirtualMacMicDevice`)** - Pipes Bulk/Interrupt reales, captura `AVAudioEngine` 48 kHz y comprobador de releases SHA-256.
- 🐧 **Control Suite Linux Sincronizado y Servidor MCP (`usbanywhere-ctl`, `usbanywhere-mcp.py`)**.

## 🆕 Novedades en v3.4.0

- 🔒 **Lista Blanca de IPs y Auth por Token en API de Control (`usbanywhere-ctl`, `ControlServer.swift`)** — Filtrado opcional `allowed_ips` y autenticación `control_token` por HMAC en tiempo constante sobre TCP `3241` (`policy allow-ip|deny-ip|set-token|clear-token`).
- 💾 **Detección de Almacenamiento UAS** — Detecta unidades USB Attached SCSI (`uas`) junto a `usb-storage` y muestra avisos de compatibilidad antes de compartir SSDs externos.
- 🛡️ **Endurecimiento de Lista Blanca en Windows (`DiscoveryResponderService.cs`)** — Aplica la lista blanca de IPs configurada también sobre las consultas de inventario en TCP `3241`.

---

## ✨ Características Principales

- 🖥️ **Soporte de Servidor Windows y 🍎 macOS** — Comparte periféricos desde tu PC Windows o tu Mac hacia cualquier cliente de red local, Wi-Fi o VPN.
- 📡 **Auto-Descubrimiento Multi-Nivel** — Respondedor nativo UDP 3241 y difusión de servicio Zeroconf mDNS para localización instantánea desde clientes Windows y Android.
- 🎮 **Ideal para Joysticks, SimRacing y Gaming** — Reenvía palancas de vuelo, volantes, mandos, tarjetas de sonido/DAC y adaptadores serie con mínima latencia.
- 🔧 **Cero Configuración en Windows** — Instala automáticamente los drivers firmados VBoxUSB en el primer arranque (y sustituye `usbipd-win` si estaba instalado).
- ⚡ **Auto-Instalación en 1 Clic en macOS** — Script automatizado vía curl/bash que compila e instala el demonio Swift con servicio en segundo plano `LaunchDaemon`.
- 📤 **Compartir en 1 Clic & Compartir Todo** — Conmutadores individuales o botón **⚡ Compartir Todo**.
- 🔄 **Auto-Bind Persistente** — Vuelve a compartir automáticamente periféricos memorizados por `VID:PID` al reconectarse.
- 🛡️ **Seguridad y Firewall Reforzado** — Reglas de Windows Firewall acotadas a la subred local; demonio macOS seguro.
- 🎨 **Temas Dinámicos Claro y Oscuro (Windows)** — Cambio de tema en tiempo real, interfaz en 15 idiomas (botón Inglés ↔ Sistema) y diagnóstico redactado en 1 clic.

---

## 🚀 Inicio Rápido — Servidor Windows

1. Descarga `USBAnywhere-Server_Setup_v4.0.0.exe` o el archivo ZIP portable desde [USBAnywhere Server Última Release](https://github.com/oscarlosu-lab/USBAnywhere-Server/releases/latest).
2. Inicia `USBAnywhere-Server.exe` normalmente (`asInvoker`, sin pedir UAC al abrir; la elevación se solicita bajo demanda solo al instalar o vincular drivers).
3. Haz clic en **📤 Compartir** en cualquier periférico (o en **⚡ Compartir Todo**).
4. Haz clic en la **etiqueta verde con la IP** en la barra superior para copiar la dirección de tu servidor.
5. Abre **[USBAnywhere Client](https://github.com/oscarlosu-lab/USBAnywhere)** en tu PC cliente, escribe la IP y ¡conéctate!

---

## 🍎 Inicio Rápido — Servidor macOS

En tu Mac (Apple Silicon o Intel), abre la **Terminal** y ejecuta:

```bash
curl -fsSL https://raw.githubusercontent.com/oscarlosu-lab/USBAnywhere-Server/main/scripts/install-server-mac.sh | sudo bash
```

Para listar los periféricos y verificar el estado:
```bash
usbanywhere-server-mac list
```

Consulta el [Manual de macOS en Español](docs/USAGE_MACOS_ES.md) o en [Inglés](docs/USAGE_MACOS_EN.md) para más detalles.

---

## 🐧 Inicio Rápido — Servidor y Cliente Linux (`usbanywhere-ctl` v4.0.0)

En tu equipo Linux o Raspberry Pi, abre la **Terminal** y ejecuta:

```bash
curl -fsSL https://raw.githubusercontent.com/oscarlosu-lab/USBAnywhere-Server/main/scripts/install-server-linux.sh | sudo bash
```

**Uso de `usbanywhere-ctl` como Cliente Linux (`vhci_hcd` + On-Demand `TCP 3241`)**:
```bash
sudo usbanywhere-ctl scan                        # Descubrir servidores USBAnywhere en LAN y VPN
sudo usbanywhere-ctl remote 192.168.1.50         # Listar dispositivos USB remotos (exportados + On-Demand)
sudo usbanywhere-ctl connect 192.168.1.50 1-1.4  # Vincular dinámicamente y conectar el periférico remoto
sudo usbanywhere-ctl ports                       # Ver puertos virtuales USB conectados localmente
sudo usbanywhere-ctl disconnect all              # Desconectar y devolver el periférico al host remoto
```

---

## 🎛️ Suite de Control USBAnywhere (`usbanywhere-ctl`)

Tanto en macOS como en Linux se instala automáticamente la **Suite de Control USBAnywhere** (`usbanywhere-ctl`), una herramienta interactiva con interfaz TUI y CLI sin dependencias externas:

```bash
# Abrir el panel de control interactivo (Dashboard TUI):
usbanywhere-ctl

# Diagnóstico de salud del sistema (módulos, puertos, permisos):
usbanywhere-ctl doctor

# Autoverificación del protocolo binario USB/IP en bucle local:
usbanywhere-ctl test

# Gestión del servicio en segundo plano (launchd / systemd):
usbanywhere-ctl status
sudo usbanywhere-ctl start
sudo usbanywhere-ctl stop
sudo usbanywhere-ctl restart

# Actualización del servidor y Control Suite (conserva /etc/usbanywhere):
usbanywhere-ctl update --check
sudo usbanywhere-ctl update
sudo usbanywhere-ctl update --force

# Inventario y exportación de dispositivos:
usbanywhere-ctl list
sudo usbanywhere-ctl share 1-1
sudo usbanywhere-ctl unshare 1-1

# Política de seguridad (TCP 3241) y parche DualSense SBC:
sudo usbanywhere-ctl policy show
sudo usbanywhere-ctl policy allow-ip 192.168.1.50
sudo usbanywhere-ctl policy set-token <secreto>
sudo usbanywhere-ctl fix-dualsense enable

# Monitorización de logs en tiempo real:
usbanywhere-ctl logs
```

---

## 🔗 Ecosistema USBAnywhere

| Componente | Plataforma / Rol | Descripción |
|---|---|---|
| **[USBAnywhere Client](https://github.com/oscarlosu-lab/USBAnywhere)** | 🖥️ Windows 10/11 (x64 / ARM64) | Conexión a periféricos remotos con drivers certificados WHQL y motor WSK |
| **[USBAnywhere Server](https://github.com/oscarlosu-lab/USBAnywhere-Server)** | 🌐 Windows & 🍎 macOS | Servidor USB/IP de escritorio con interfaz gráfica (Windows) y demonio Swift (macOS) |
| **[USBAnywhere Android](https://github.com/oscarlosu-lab/USBAnywhere-Android)** | 📱 Android & Android TV | Servidor USB/IP sin root, automatización Sunshine y háptica DualSense |
| **[Script Servidor Linux](https://github.com/oscarlosu-lab/USBAnywhere/blob/main/scripts/install-server.sh)** | 🐧 Linux & Raspberry Pi | Script en 1 clic para auto-exportar dispositivos por udev/kernel |
| **[Sitio Web Oficial](https://oscarlosu-lab.github.io/USBAnywhere/)** | 🌍 Portal Web | Guías interactivas, documentación y descargas |
| **[Comunidad Reddit](https://www.reddit.com/r/UsbAnywhere/)** | 💬 r/UsbAnywhere | Soporte, debates, configuraciones de la comunidad y avisos |
| **[Apoyo en Ko-fi](https://ko-fi.com/oscarlosu)** | ☕ Comunidad | Apoya el hosting, pruebas de drivers e ingeniería de código abierto |

## ⚙️ Requisitos

- **Windows**: Windows 10/11 (x64), arranque estándar (`asInvoker`; elevación UAC bajo demanda para instalación/bind de drivers), puerto TCP 3240.
- **macOS**: macOS 12 Monterey o superior (Apple Silicon M1/M2/M3/M4 o Intel x86_64), puerto TCP 3240.

## 🙏 Créditos

- **[@drowhunter](https://github.com/drowhunter)** — Feedback y pruebas para el arranque `asInvoker` con elevación UAC bajo demanda en Windows.

## 📄 Licencia

Este proyecto está bajo licencia **GNU General Public License v3.0 (GPLv3)**. **El copyleft de GPLv3 prohíbe la reutilización comercial propietaria de código cerrado** y exige conservar todos los avisos de copyright con atribución visible a **oscarlosu-lab** (`https://github.com/oscarlosu-lab`) ante cualquier reutilización total o parcial.

Consulta el archivo [LICENSE](LICENSE) para conocer los términos completos.

---

Desarrollado por [oscarlosu-lab](https://github.com/oscarlosu-lab)
