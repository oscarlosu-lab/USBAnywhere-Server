namespace USBAnywhere.Server.Services;

/// <summary>
/// Localization service - translation dictionaries for the 15 supported UI languages.
/// ES/EN live here; the remaining languages are in LocalizationService.Languages.cs.
/// </summary>
public partial class LocalizationService
{
    /// <summary>UI languages supported by the app (BCP-47 codes).</summary>
    public static readonly string[] SupportedLanguages =
    {
        "es", "en", "zh-CN", "ja", "ko", "de", "fr", "pt", "hi", "ar", "ru", "it", "id", "tr", "pl"
    };

    private readonly Dictionary<string, Dictionary<string, string>> _translations;

    public LocalizationService()
    {
        _translations = new Dictionary<string, Dictionary<string, string>>
        {
            ["es"] = new Dictionary<string, string>
            {
                // Window & Header
                ["title"] = "USBAnywhere Server",
                ["subtitle"] = "Servidor USB/IP para Windows — Ecosistema USBAnywhere",
                ["tip_ip_badge"] = "Haz clic para copiar la IP del servidor para el cliente USBAnywhere",
                ["tip_client_btn"] = "Abrir Cliente USBAnywhere o copiar IP del servidor",
                ["tip_lang_btn"] = "Cambiar idioma: inglés ↔ idioma del sistema",
                ["tip_theme_btn"] = "Cambiar tema (Oscuro/Claro)",
                ["tip_update_btn"] = "Buscar actualizaciones",
                ["tip_settings_btn"] = "Configuración",
                ["tip_tray_btn"] = "Minimizar a la bandeja del sistema",

                // Buttons
                ["btn_update"] = "⬆️ Actualizar",
                ["btn_settings"] = "⚙️ Ajustes",
                ["btn_tray"] = "🔽 Minimizar",
                ["btn_diagnostics"] = "🔍 Diagnóstico",
                ["btn_refresh"] = "🔄 Actualizar",
                ["btn_share_all"] = "⚡ Compartir Todo",
                ["btn_client"] = "🔗 Cliente USBAnywhere",
                ["btn_uninstall"] = "🗑️ Desinstalar Driver",
                ["btn_share"] = "📤 Compartir",
                ["btn_stop"] = "🚫 Detener",
                ["btn_disconnect_client"] = "⏏ Desconectar",
                ["tip_disconnect_client"] = "Desconecta a quien lo está usando. El dispositivo sigue compartido para otro equipo, y el que se desconecta no puede volver durante 5 minutos.",
                ["log_capture_in_use"] = "⚠️ No se puede ceder {0} ({1}): un programa de este PC lo está usando. Ciérralo y vuelve a conectar desde el otro equipo.",
                ["log_capture_needs_admin"] = "⚠️ No se puede ceder {0} ({1}): abre el servidor como administrador y vuelve a conectar desde el otro equipo.",
                ["log_client_disconnected"] = "⏏ {0} desconectado de su cliente y libre para otro equipo",
                ["btn_clear"] = "Limpiar",

                // Headers & Columns
                ["header_devices"] = "📱 Dispositivos USB Locales",
                ["header_log"] = "📋 Registro de Actividad",
                ["col_icon"] = "🔌",
                ["col_type"] = "Tipo",
                ["col_busid"] = "Bus ID",
                ["col_device"] = "Nombre del Dispositivo",
                ["col_vid_pid"] = "VID:PID",
                ["col_status"] = "Estado",
                ["col_action"] = "Acción",

                // Device Types
                ["type_keyboard"] = "Teclado",
                ["type_mouse"] = "Ratón",
                ["type_gamepad"] = "Mando / Juego",
                ["type_headset"] = "Auriculares",
                ["type_microphone"] = "Micrófono",
                ["type_camera"] = "Cámara / Webcam",
                ["type_storage"] = "Almacenamiento",
                ["type_hub"] = "Hub USB",
                ["type_bluetooth"] = "Bluetooth",
                ["type_printer"] = "Impresora",
                ["type_mobile"] = "Móvil / Tablet",
                ["type_audio"] = "Dispositivo de Audio",
                ["type_serial"] = "Serie / UART",
                ["type_device"] = "Dispositivo USB",

                // Status
                ["status_checking"] = "Comprobando servicio...",
                ["status_shared"] = "Compartido",
                ["status_shared_forced"] = "Compartido (forzado)",
                ["status_attached"] = "Conectado (Cliente)",
                ["status_not_shared"] = "No compartido",
                ["status_ready"] = "Listo",
                ["status_running"] = "Servidor activo en puerto 3240",
                ["status_not_available"] = "No se puede compartir ahora",
                ["device_count"] = "{0} dispositivo(s)",

                // Badges
                ["badge_admin"] = "ADMIN",
                ["badge_user"] = "USUARIO",
                ["badge_admin_tooltip"] = "Ejecutando con privilegios de Administrador",
                ["badge_user_tooltip"] = "Modo usuario estándar (eleva bajo demanda). Clic para reiniciar como Administrador.",
                ["badge_portable"] = "PORTABLE",
                ["badge_installed"] = "INSTALADO",

                // Log Messages
                ["log_server_started"] = "🌐 USBAnywhere Server v{0} — Servidor USB/IP para Windows",
                ["log_driver_detected"] = "✅ Driver USB listo",
                ["log_usb_conflict"] = "⚠️ {0} está abierto en este PC y puede quedarse con los dispositivos USB. Si alguno no conecta, ciérralo y vuelve a intentarlo.",
                ["log_driver_not_installed"] = "⚠️ Falta el driver USB",
                ["log_driver_installing"] = "📦 Instalando el driver USB...",
                ["log_driver_installed_ok"] = "✅ Driver USB instalado",
                ["log_driver_install_fail"] = "❌ No se pudo instalar el driver USB. Acepta el permiso de administrador e inténtalo de nuevo.",
                ["log_driver_skipped"] = "ℹ️ Instalación del driver omitida por el usuario",
                ["log_driver_unavailable_warn"] = "⚠️ La función de compartir USB no estará disponible sin el driver",
                ["log_service_reinitialized"] = "🔄 Servicio re-inicializado",
                ["log_list_refreshed"] = "🔄 Lista de dispositivos actualizada",
                ["log_refresh_error"] = "⚠️ Error al actualizar lista: {0}",
                ["log_sharing_device"] = "📤 Compartiendo dispositivo {0}...",
                ["log_device_shared"] = "✅ Dispositivo {0} compartido exitosamente",
                ["log_stopping_device"] = "🚫 Deteniendo compartición de {0}...",
                ["log_device_stopped"] = "✅ Dispositivo {0} detenido",
                ["log_invalid_busid"] = "❌ Formato de Bus ID inválido: {0}",
                ["log_autobind_trigger"] = "⚡ Auto-compartiendo dispositivo guardado: {0} ({1})",
                ["log_autounbind_trigger"] = "🔌 Desconexión de cliente en {0} ({1}): liberando al host local (Auto-Unbind)...",
                ["log_share_all_all_done"] = "ℹ️ Todos los dispositivos compatibles ya están compartidos.",
                ["log_share_all_result"] = "⚡ Compartidos {0}/{1} dispositivos.",
                ["log_ip_copied"] = "📋 IP del servidor copiada al portapapeles: {0} (puerto TCP 3240)",
                ["log_client_launched"] = "🔗 Cliente USBAnywhere iniciado ({0}) — IP {1} copiada al portapapeles.",
                ["log_uninstalling_driver"] = "🗑️ Quitando el driver USB...",
                ["log_driver_uninstalled"] = "✅ Driver USB quitado",
                ["log_checking_updates"] = "🔍 Buscando actualizaciones...",
                ["log_update_status"] = "📊 Versión actual: v{0} | Última: v{1}",
                ["log_update_available"] = "⬆️ Nueva versión disponible: v{0}",
                ["log_update_downloading"] = "📥 Descargando actualización...",
                ["log_update_failed"] = "❌ Error en actualización: {0}",
                ["log_update_latest"] = "✅ Tienes la última versión instalada (v{0})",
                ["log_lang_changed"] = "🌐 Idioma cambiado a: Español",
                ["log_theme_changed"] = "🎨 Tema cambiado a: {0}",
                ["log_settings_saved"] = "⚙️ Configuración guardada",
                ["log_diagnostics_shown"] = "🔍 Diagnóstico mostrado",

                // Update Prompts
                ["update_available_title"] = "Actualización Disponible",
                ["update_available_prompt"] = "Nueva versión disponible: v{0}\n\n{1}\n\n¿Desea descargar e instalar la actualización ahora?",
                ["update_downloading_status"] = "Descargando actualización...",
                ["update_banner_title"] = "Nueva versión disponible: v{0}",
                ["update_btn_now"] = "Actualizar ahora",
                ["update_btn_postpone"] = "Posponer",
                ["update_btn_skip"] = "No actualizar",
                ["chk_auto_check_updates"] = "Comprobar actualizaciones al iniciar",
                ["update_checking_status"] = "Buscando actualizaciones...",
                ["update_error_status"] = "Error: {0}",

                // Driver Prompts
                ["driver_missing_title"] = "Driver no encontrado",
                ["driver_missing_prompt"] = "Falta el driver USB.\n\nEste componente es necesario para compartir dispositivos USB por red con clientes USBAnywhere.\n\n¿Desea instalar el driver ahora?",
                ["log_legacy_found"] = "⚠️ usbipd-win está instalado y ocupa el puerto. Hay que sustituirlo.",
                ["legacy_replace_title"] = "Sustituir usbipd-win",
                ["legacy_replace_prompt"] = "USBAnywhere ya no necesita usbipd-win: ahora comparte los USB por sí mismo.\n\nSe desinstalará usbipd-win y se conservarán los dispositivos que tenías compartidos. Si lo usas con WSL u otros programas, dejará de funcionar en ellos.\n\n¿Continuar?",
                ["log_driver_reboot"] = "🔄 Reinicia Windows para terminar la instalación",
                ["driver_uninstall_title"] = "Quitar el driver USB",
                ["driver_uninstall_prompt"] = "Se quitará el driver USB y dejarás de compartir dispositivos.\n\n¿Está seguro?",

                // Client Launch Prompt
                ["client_prompt_title"] = "Ecosistema USBAnywhere",
                ["client_prompt_msg"] = "IP de este servidor copiada al portapapeles: {0} (Puerto TCP 3240).\n\nConéctese desde USBAnywhere Client introduciendo esta IP en la pestaña de conexión.\n\n¿Desea abrir la página oficial de USBAnywhere Client en GitHub?",

                // Tray
                ["tray_open"] = "Abrir USBAnywhere Server",
                ["tray_exit"] = "Salir",
                ["tray_minimized"] = "Ejecutándose en segundo plano. Doble clic para restaurar.",

                // Settings Window
                ["settings_title"] = "⚙️ Ajustes - USBAnywhere Server",
                ["settings_subtitle"] = "Configuración y preferencias de USBAnywhere Server",
                ["sec_general"] = "🏠 GENERAL",
                ["chk_start_windows"] = "Iniciar con Windows",
                ["chk_start_minimized"] = "Iniciar minimizado en la bandeja del sistema",
                ["chk_show_notifications"] = "Mostrar notificaciones emergentes",
                ["chk_check_updates"] = "Buscar actualizaciones al iniciar",
                ["sec_autobind"] = "🔗 AUTO-BIND (Compartición USB Persistente)",
                ["chk_autobind"] = "Activar Auto-Bind para dispositivos compartidos",
                ["desc_autobind"] = "Cuando está activado, los dispositivos que compartas se volverán a compartir automáticamente al conectarlos.",
                ["chk_autounbind"] = "Liberar dispositivo al desconectar el cliente (Auto-Unbind)",
                ["desc_autounbind"] = "Cuando el cliente remoto se desconecta, desvincula automáticamente el dispositivo y lo devuelve al host local.",
                ["sec_security"] = "🔒 SEGURIDAD",
                ["chk_whitelist"] = "Activar lista blanca de IP",
                ["chk_require_pin"] = "Requerir PIN antes de compartir dispositivos",
                ["sec_network"] = "🌐 RED (Puerto TCP 3240)",
                ["btn_firewall"] = "🛡️ Configurar Firewall",
                ["fw_configured"] = "✅ Configurado (TCP 3240)",
                ["fw_not_configured"] = "⚠️ No configurado",
                ["lbl_bind_address"] = "IP de escucha (vacío = todas las interfaces):",
                ["hint_bind_address"] = "Déjalo vacío para escuchar en todas (0.0.0.0) o indica una IP LAN/VPN concreta",
                ["err_invalid_bind_address"] = "Dirección IP de escucha no válida. Déjala vacía o introduce una IPv4/IPv6 válida.",
                ["chk_tls_tunnel"] = "Activar túnel TLS cifrado (Puerto 3243)",
                ["lbl_usbip_port"] = "Puerto TCP USB/IP:",
                ["err_invalid_usbip_port"] = "Puerto inválido (usa 1024-65535, distinto de 3241 y del puerto TLS).",
                ["chk_only_shared"] = "Exponer solo dispositivos compartidos explícitamente (modo estricto)",
                ["txt_only_shared_desc"] = "Si se activa, los clientes solo verán los dispositivos compartidos manualmente y no podrán activar el enlace bajo demanda.",
                ["menu_set_nickname"] = "✏️ Establecer alias...",
                ["nickname_prompt_title"] = "Alias del dispositivo",
                ["nickname_prompt_msg"] = "Alias visible para todos los clientes en {0} ({1}):\nDéjalo vacío para quitar el alias.",
                ["log_nickname_saved"] = "🏷️ Alias guardado para {0}: {1}",
                ["log_nickname_cleared"] = "🏷️ Alias eliminado para {0}",
                ["log_system_resumed"] = "☀️ Sistema reanudado tras suspensión: sincronizando estado USB...",
                ["sec_advanced"] = "⚙️ AVANZADO",
                ["lbl_refresh_interval"] = "Intervalo de refresco:",
                ["lbl_seconds"] = "segundos",
                ["sec_backup"] = "💾 COPIA DE SEGURIDAD",
                ["btn_export"] = "📤 Exportar",
                ["btn_import"] = "📥 Importar",
                ["btn_reset"] = "Restablecer por defecto",
                ["btn_cancel"] = "Cancelar",
                ["btn_save"] = "💾 Guardar",

                // Settings Dialogs
                ["fw_already_title"] = "Firewall ya configurado",
                ["fw_already_prompt"] = "La regla del Firewall ya está configurada.\n\n¿Desea ELIMINAR la regla?",
                ["fw_confirm_title"] = "Configurar Firewall",
                ["fw_confirm_prompt"] = "Esto creará una regla en el Firewall de Windows para permitir conexiones entrantes de USBAnywhere en el puerto TCP 3240.\n\n¿Desea continuar?",
                ["fw_success_title"] = "Firewall Configurado",
                ["fw_success_msg"] = "✅ Regla de Firewall creada exitosamente!\n\nEl puerto TCP 3240 está abierto para conexiones USBAnywhere.",
                ["fw_error_title"] = "Error",
                ["fw_error_msg"] = "❌ No se pudo crear la regla de Firewall.\n\nAsegúrese de ejecutar como Administrador.",
                ["export_title"] = "Exportar Configuración",
                ["export_success_title"] = "Exportación Exitosa",
                ["export_success_msg"] = "Configuración exportada a:\n{0}",
                ["import_title"] = "Importar Configuración",
                ["import_success_title"] = "Importación Exitosa",
                ["import_success_msg"] = "¡Configuración importada exitosamente!",
                ["import_fail_title"] = "Fallo de Importación",
                ["import_fail_msg"] = "No se pudo importar la configuración. Compruebe el formato del archivo.",
                ["reset_title"] = "Restablecer Configuración",
                ["reset_prompt"] = "¿Está seguro de que desea restablecer todos los ajustes a los valores predeterminados?",

                // Diagnostics
                ["diag_title"] = "Diagnóstico de USBAnywhere Server",
                ["diag_server_ip"] = "IP del Servidor: {0}:3240",
                ["diag_current_log"] = "Log actual: {0}",
                ["btn_export_log"] = "🔧 Exportar log",
                ["tooltip_export_log"] = "Exportar paquete ZIP de diagnóstico detallado para soporte",
                ["log_diagnostics_exported"] = "🔧 Diagnóstico exportado: {0}",
                ["diag_export_title"] = "Diagnóstico exportado",
                ["diag_export_prompt"] = "Paquete de diagnóstico guardado en:\n{0}\n\nSe ha abierto la carpeta con el archivo seleccionado para que puedas arrastrarlo a Discord o GitHub.\n\n¿Quieres abrir la página de Issues en GitHub para reportarlo ahora?",
                ["diag_export_failed"] = "❌ Error al exportar diagnóstico: {0}",
                ["diag_quick_export_footer"] = "¿Quieres exportar el paquete completo (.zip) con logs ahora?",

                // App Startup
                // UI language rollout (15 languages)
                ["ui_error_title"] = "Error en USBAnywhere Server",
                ["ui_status_not_shared"] = "No compartido",
                ["ui_status_shared"] = "Compartido",
                ["ui_status_shared_forced"] = "Compartido (forzado)",
                ["ui_status_attached"] = "Conectado (Cliente)",
                ["app_already_running"] = "USBAnywhere Server ya se encuentra en ejecución.",
                ["app_unexpected_error"] = "Ocurrió un error inesperado:\n\n{0}\n\nEl error ha sido registrado.",
                ["tooltip_lang_menu"] = "Elegir entre 15 idiomas",
                ["exp_activity_log"] = "Registro de actividad",
                ["empty_devices_hint"] = "Conecta un dispositivo USB o pulsa Actualizar para ver los dispositivos listos para compartir.",
                ["diag_ready_title"] = "Diagnóstico 1-Clic listo",
                ["diag_ready_summary"] = "Informe enmascarado copiado al portapapeles y guardado en:\n{0}",
                ["diag_open_issue"] = "🌐 Abrir Issue en GitHub",
                ["diag_export_zip"] = "📦 Exportar ZIP completo",
                ["diag_close"] = "Cerrar",
                ["status_ready_friendly"] = "Servidor listo en el puerto {0}",
            },

            ["en"] = new Dictionary<string, string>
            {
                // Window & Header
                ["title"] = "USBAnywhere Server",
                ["subtitle"] = "Windows USB/IP Server — USBAnywhere Ecosystem",
                ["tip_ip_badge"] = "Click to copy Server IP for USBAnywhere Client",
                ["tip_client_btn"] = "Open USBAnywhere Client or copy Server IP",
                ["tip_lang_btn"] = "Switch language: English ↔ system language",
                ["tip_theme_btn"] = "Switch theme (Dark/Light)",
                ["tip_update_btn"] = "Check for Updates",
                ["tip_settings_btn"] = "Settings",
                ["tip_tray_btn"] = "Minimize to System Tray",

                // Buttons
                ["btn_update"] = "⬆️ Update",
                ["btn_settings"] = "⚙️ Settings",
                ["btn_tray"] = "🔽 To Tray",
                ["btn_diagnostics"] = "🔍 Diagnostics",
                ["btn_refresh"] = "🔄 Refresh",
                ["btn_share_all"] = "⚡ Share All",
                ["btn_client"] = "🔗 USBAnywhere Client",
                ["btn_uninstall"] = "🗑️ Uninstall Driver",
                ["btn_share"] = "📤 Share",
                ["btn_stop"] = "🚫 Stop",
                ["btn_disconnect_client"] = "⏏ Disconnect",
                ["tip_disconnect_client"] = "Disconnects whoever is using it. The device stays shared for another computer, and the one disconnected cannot come back for 5 minutes.",
                ["log_capture_in_use"] = "⚠️ Cannot hand over {0} ({1}): a program on this PC is using it. Close it and connect again from the other computer.",
                ["log_capture_needs_admin"] = "⚠️ Cannot hand over {0} ({1}): open the server as administrator and connect again from the other computer.",
                ["log_client_disconnected"] = "⏏ {0} disconnected from its client and free for another computer",
                ["btn_clear"] = "Clear",

                // Headers & Columns
                ["header_devices"] = "📱 Local USB Devices",
                ["header_log"] = "📋 Activity Log",
                ["col_icon"] = "🔌",
                ["col_type"] = "Type",
                ["col_busid"] = "Bus ID",
                ["col_device"] = "Device Name",
                ["col_vid_pid"] = "VID:PID",
                ["col_status"] = "Status",
                ["col_action"] = "Action",

                // Device Types
                ["type_keyboard"] = "Keyboard",
                ["type_mouse"] = "Mouse",
                ["type_gamepad"] = "Gamepad / Controller",
                ["type_headset"] = "Headset",
                ["type_microphone"] = "Microphone",
                ["type_camera"] = "Camera / Webcam",
                ["type_storage"] = "Storage",
                ["type_hub"] = "USB Hub",
                ["type_bluetooth"] = "Bluetooth",
                ["type_printer"] = "Printer",
                ["type_mobile"] = "Mobile / Tablet",
                ["type_audio"] = "Audio Device",
                ["type_serial"] = "Serial / UART",
                ["type_device"] = "USB Device",

                // Status
                ["status_checking"] = "Checking service...",
                ["status_shared"] = "Shared",
                ["status_shared_forced"] = "Shared (forced)",
                ["status_attached"] = "Attached (Client)",
                ["status_not_shared"] = "Not shared",
                ["status_ready"] = "Ready",
                ["status_running"] = "Server running on port 3240",
                ["status_not_available"] = "Sharing is not available right now",
                ["device_count"] = "{0} device(s)",

                // Badges
                ["badge_admin"] = "ADMIN",
                ["badge_user"] = "USER",
                ["badge_admin_tooltip"] = "Running with Administrator privileges",
                ["badge_user_tooltip"] = "Standard user mode (elevates on demand). Click to restart as Administrator.",
                ["badge_portable"] = "PORTABLE",
                ["badge_installed"] = "INSTALLED",

                // Log Messages
                ["log_server_started"] = "🌐 USBAnywhere Server v{0} — Windows USB/IP Server",
                ["log_driver_detected"] = "✅ USB driver ready",
                ["log_usb_conflict"] = "⚠️ {0} is running on this PC and may hold on to USB devices. If a device does not connect, close it and try again.",
                ["log_driver_not_installed"] = "⚠️ The USB driver is missing",
                ["log_driver_installing"] = "📦 Installing the USB driver...",
                ["log_driver_installed_ok"] = "✅ USB driver installed",
                ["log_driver_install_fail"] = "❌ The USB driver could not be installed. Accept the administrator prompt and try again.",
                ["log_driver_skipped"] = "ℹ️ Driver installation skipped by user",
                ["log_driver_unavailable_warn"] = "⚠️ USB sharing functionality will not be available without driver",
                ["log_service_reinitialized"] = "🔄 Service reinitialized",
                ["log_list_refreshed"] = "🔄 Device list refreshed",
                ["log_refresh_error"] = "⚠️ Error refreshing list: {0}",
                ["log_sharing_device"] = "📤 Sharing device {0}...",
                ["log_device_shared"] = "✅ Device {0} shared successfully",
                ["log_stopping_device"] = "🚫 Stopping share for {0}...",
                ["log_device_stopped"] = "✅ Device {0} stopped",
                ["log_invalid_busid"] = "❌ Invalid Bus ID format: {0}",
                ["log_autobind_trigger"] = "⚡ Auto-binding saved device: {0} ({1})",
                ["log_autounbind_trigger"] = "🔌 Client disconnected from {0} ({1}): auto-releasing to local host...", 
                ["log_share_all_all_done"] = "ℹ️ All eligible devices are already shared.",
                ["log_share_all_result"] = "⚡ Shared {0}/{1} devices.",
                ["log_ip_copied"] = "📋 Server IP copied to clipboard: {0} (TCP port 3240)",
                ["log_client_launched"] = "🔗 USBAnywhere Client launched ({0}) — Server IP {1} copied to clipboard.",
                ["log_uninstalling_driver"] = "🗑️ Removing the USB driver...",
                ["log_driver_uninstalled"] = "✅ USB driver removed",
                ["log_checking_updates"] = "🔍 Checking for updates...",
                ["log_update_status"] = "📊 Current version: v{0} | Latest: v{1}",
                ["log_update_available"] = "⬆️ Update available: v{0}",
                ["log_update_downloading"] = "📥 Downloading update...",
                ["log_update_failed"] = "❌ Update failed: {0}",
                ["log_update_latest"] = "✅ You have the latest version (v{0})",
                ["log_lang_changed"] = "🌐 Language changed to: English",
                ["log_theme_changed"] = "🎨 Theme changed to: {0}",
                ["log_settings_saved"] = "⚙️ Settings saved",
                ["log_diagnostics_shown"] = "🔍 Diagnostics displayed",

                // Update Prompts
                ["update_available_title"] = "Update Available",
                ["update_available_prompt"] = "New version available: v{0}\n\n{1}\n\nDo you want to download and install the update now?",
                ["update_downloading_status"] = "Downloading update...",
                ["update_banner_title"] = "New version available: v{0}",
                ["update_btn_now"] = "Update now",
                ["update_btn_postpone"] = "Remind later",
                ["update_btn_skip"] = "Skip this version",
                ["chk_auto_check_updates"] = "Check for updates on startup",
                ["update_checking_status"] = "Checking for updates...",
                ["update_error_status"] = "Error: {0}",

                // Driver Prompts
                ["driver_missing_title"] = "Driver Not Found",
                ["driver_missing_prompt"] = "The USB driver is missing.\n\nThis component is required to share USB devices over the network with USBAnywhere clients.\n\nWould you like to install the driver now?",
                ["log_legacy_found"] = "⚠️ usbipd-win is installed and holds the port. It must be replaced.",
                ["legacy_replace_title"] = "Replace usbipd-win",
                ["legacy_replace_prompt"] = "USBAnywhere no longer needs usbipd-win: it now shares USB devices by itself.\n\nusbipd-win will be uninstalled and the devices you were sharing will be kept. If you use it with WSL or other programs, it will stop working there.\n\nContinue?",
                ["log_driver_reboot"] = "🔄 Restart Windows to finish the installation",
                ["driver_uninstall_title"] = "Remove the USB driver",
                ["driver_uninstall_prompt"] = "The USB driver will be removed and you will stop sharing devices.\n\nAre you sure?",

                // Client Launch Prompt
                ["client_prompt_title"] = "USBAnywhere Ecosystem",
                ["client_prompt_msg"] = "This server's IP has been copied to your clipboard: {0} (TCP Port 3240).\n\nConnect from USBAnywhere Client by entering this IP.\n\nWould you like to open the official USBAnywhere Client GitHub page?",

                // Tray
                ["tray_open"] = "Open USBAnywhere Server",
                ["tray_exit"] = "Exit",
                ["tray_minimized"] = "Running in background. Double-click to restore.",

                // Settings Window
                ["settings_title"] = "⚙️ Settings - USBAnywhere Server",
                ["settings_subtitle"] = "Configure USBAnywhere Server preferences",
                ["sec_general"] = "🏠 GENERAL",
                ["chk_start_windows"] = "Start with Windows",
                ["chk_start_minimized"] = "Start minimized to System Tray",
                ["chk_show_notifications"] = "Show balloon notifications",
                ["chk_check_updates"] = "Check for updates on startup",
                ["sec_autobind"] = "🔗 AUTO-BIND (Persistent USB Sharing)",
                ["chk_autobind"] = "Enable Auto-Bind for shared devices",
                ["desc_autobind"] = "When enabled, devices you share will automatically be re-shared whenever they are plugged in.",
                ["chk_autounbind"] = "Auto-unbind on client disconnect (Release to local PC)",
                ["desc_autounbind"] = "When a remote client disconnects, automatically unbinds the USB device and restores it to the local operating system.",
                ["sec_security"] = "🔒 SECURITY",
                ["chk_whitelist"] = "Enable IP Whitelist",
                ["chk_require_pin"] = "Require PIN before sharing devices",
                ["sec_network"] = "🌐 NETWORK (TCP Port 3240)",
                ["btn_firewall"] = "🛡️ Configure Firewall",
                ["fw_configured"] = "✅ Configured (TCP 3240)",
                ["fw_not_configured"] = "⚠️ Not configured",
                ["lbl_bind_address"] = "Bind interface IP (empty = all interfaces):",
                ["hint_bind_address"] = "Leave empty for all interfaces (0.0.0.0) or enter a specific LAN/VPN IP",
                ["err_invalid_bind_address"] = "Invalid bind IP address. Leave empty or enter a valid IPv4/IPv6 address.",
                ["chk_tls_tunnel"] = "Enable TLS Encrypted Tunnel (Port 3243)",
                ["lbl_usbip_port"] = "USB/IP TCP port:",
                ["err_invalid_usbip_port"] = "Invalid port (use 1024-65535, different from 3241 and the TLS port).",
                ["chk_only_shared"] = "Only expose explicitly shared devices (Strict Shared-Only mode)",
                ["txt_only_shared_desc"] = "When enabled, remote clients only see devices you explicitly share and cannot trigger on-demand binding for other USB ports.",
                ["menu_set_nickname"] = "✏️ Set Nickname...",
                ["nickname_prompt_title"] = "Device Nickname",
                ["nickname_prompt_msg"] = "Friendly name shown to all clients for {0} ({1}):\nLeave empty to clear the nickname.",
                ["log_nickname_saved"] = "🏷️ Nickname saved for {0}: {1}",
                ["log_nickname_cleared"] = "🏷️ Nickname cleared for {0}",
                ["log_system_resumed"] = "☀️ System resumed from sleep: syncing USB state...",
                ["sec_advanced"] = "⚙️ ADVANCED",
                ["lbl_refresh_interval"] = "Refresh interval:",
                ["lbl_seconds"] = "seconds",
                ["sec_backup"] = "💾 BACKUP",
                ["btn_export"] = "📤 Export",
                ["btn_import"] = "📥 Import",
                ["btn_reset"] = "Reset to Defaults",
                ["btn_cancel"] = "Cancel",
                ["btn_save"] = "💾 Save",

                // Settings Dialogs
                ["fw_already_title"] = "Firewall Already Configured",
                ["fw_already_prompt"] = "Firewall rule is already configured.\n\nDo you want to REMOVE the rule?",
                ["fw_confirm_title"] = "Configure Firewall",
                ["fw_confirm_prompt"] = "This will create a Windows Firewall rule to allow incoming USBAnywhere connections on TCP port 3240.\n\nDo you want to proceed?",
                ["fw_success_title"] = "Firewall Configured",
                ["fw_success_msg"] = "✅ Firewall rule created successfully!\n\nPort 3240 is now open for USBAnywhere connections.",
                ["fw_error_title"] = "Error",
                ["fw_error_msg"] = "❌ Failed to create firewall rule.\n\nMake sure you're running as Administrator.",
                ["export_title"] = "Export Settings",
                ["export_success_title"] = "Export Successful",
                ["export_success_msg"] = "Settings exported to:\n{0}",
                ["import_title"] = "Import Settings",
                ["import_success_title"] = "Import Successful",
                ["import_success_msg"] = "Settings imported successfully!",
                ["import_fail_title"] = "Import Failed",
                ["import_fail_msg"] = "Failed to import settings. Check the file format.",
                ["reset_title"] = "Reset Settings",
                ["reset_prompt"] = "Are you sure you want to reset all settings to defaults?",

                // Diagnostics
                ["diag_title"] = "USBAnywhere Server Diagnostics",
                ["diag_server_ip"] = "Server IP: {0}:3240",
                ["diag_current_log"] = "Current Log: {0}",
                ["btn_export_log"] = "🔧 Export Log",
                ["tooltip_export_log"] = "Export detailed diagnostic ZIP bundle for support",
                ["log_diagnostics_exported"] = "🔧 Diagnostics exported: {0}",
                ["diag_export_title"] = "Diagnostics Exported",
                ["diag_export_prompt"] = "Diagnostic bundle saved to:\n{0}\n\nThe folder has been opened with the ZIP selected so you can drag-and-drop it into Discord or GitHub.\n\nWould you like to open the GitHub Issues page now?",
                ["diag_export_failed"] = "❌ Failed to export diagnostics: {0}",
                ["diag_quick_export_footer"] = "Would you like to export the full diagnostic bundle (.zip) with logs now?",

                // App Startup
                // UI language rollout (15 languages)
                ["ui_error_title"] = "USBAnywhere Server Error",
                ["ui_status_not_shared"] = "Not shared",
                ["ui_status_shared"] = "Shared",
                ["ui_status_shared_forced"] = "Shared (forced)",
                ["ui_status_attached"] = "Attached (Client)",
                ["app_already_running"] = "USBAnywhere Server is already running.",
                ["app_unexpected_error"] = "An unexpected error occurred:\n\n{0}\n\nThe error has been logged.",
                ["tooltip_lang_menu"] = "Choose from 15 languages",
                ["exp_activity_log"] = "Activity Log",
                ["empty_devices_hint"] = "Connect a USB device or click Refresh to list local devices ready to share.",
                ["diag_ready_title"] = "1-Click Diagnostics Ready",
                ["diag_ready_summary"] = "Masked report copied to clipboard and saved to:\n{0}",
                ["diag_open_issue"] = "🌐 Open GitHub Issue",
                ["diag_export_zip"] = "📦 Export Full ZIP",
                ["diag_close"] = "Close",
                ["status_ready_friendly"] = "Server ready on port {0}",
            }
        };

        AddExtraLanguages(_translations);
    }

    /// <summary>
    /// Maps any culture name (e.g. "pt-BR", "zh_Hans", "AR") to a supported language code, or "" if unsupported.
    /// </summary>
    public static string NormalizeLanguage(string? language)
    {
        if (string.IsNullOrWhiteSpace(language)) return string.Empty;
        string lang = language.Trim().Replace('_', '-');
        foreach (var supported in SupportedLanguages)
        {
            if (string.Equals(supported, lang, StringComparison.OrdinalIgnoreCase)) return supported;
        }
        string primary = lang.Split('-')[0].ToLowerInvariant();
        if (primary == "zh") return "zh-CN";
        if (primary == "in") return "id"; // legacy ISO code for Indonesian
        foreach (var supported in SupportedLanguages)
        {
            if (supported == primary) return supported;
        }
        return string.Empty;
    }

    /// <summary>Operating system UI language mapped to a supported language (English if unsupported).</summary>
    public static string GetSystemLanguage()
    {
        string lang = NormalizeLanguage(System.Globalization.CultureInfo.CurrentUICulture.Name);
        return lang.Length > 0 ? lang : "en";
    }

    /// <summary>Saved language if supported, otherwise the system language.</summary>
    public static string ResolveLanguage(string? saved)
    {
        string lang = NormalizeLanguage(saved);
        return lang.Length > 0 ? lang : GetSystemLanguage();
    }

    public static bool IsSystemEnglish() =>
        string.Equals(GetSystemLanguage(), "en", StringComparison.OrdinalIgnoreCase);

    public static readonly (string Code, string NativeName)[] LanguageMenuItems =
    [
        ("en", "English"),
        ("es", "Español"),
        ("zh-CN", "简体中文"),
        ("ja", "日本語"),
        ("ko", "한국어"),
        ("de", "Deutsch"),
        ("fr", "Français"),
        ("pt", "Português"),
        ("hi", "हिन्दी"),
        ("ar", "العربية"),
        ("ru", "Русский"),
        ("it", "Italiano"),
        ("id", "Bahasa Indonesia"),
        ("tr", "Türkçe"),
        ("pl", "Polski")
    ];

    /// <summary>Language button: switches between English and the system language.</summary>
    public static string ToggleLanguage(string current) =>
        current == "en" ? GetSystemLanguage() : "en";

    public static bool IsRightToLeft(string language) =>
        string.Equals(language, "ar", StringComparison.OrdinalIgnoreCase);

    public static System.Windows.FlowDirection GetFlowDirection(string language) =>
        IsRightToLeft(language) ? System.Windows.FlowDirection.RightToLeft : System.Windows.FlowDirection.LeftToRight;

    public static string GetLanguageBadge(string language) =>
        "🌐 " + (string.IsNullOrEmpty(language) ? "EN" : language.Split('-')[0].ToUpperInvariant());

    /// <summary>Translation table of one language (null if unsupported). Used by coverage tests.</summary>
    public IReadOnlyDictionary<string, string>? GetLanguageTable(string language) =>
        _translations.TryGetValue(language, out var dict) ? dict : null;

    public string GetText(string key, string language = "en")
    {
        if (_translations.TryGetValue(language, out var langDict) && langDict.TryGetValue(key, out var text))
            return text;

        if (_translations.TryGetValue("en", out var enDict) && enDict.TryGetValue(key, out var enText))
            return enText;

        return key;
    }

    public string GetText(string key, string language, params object[] args)
    {
        var text = GetText(key, language);
        try
        {
            return string.Format(text, args);
        }
        catch
        {
            return text;
        }
    }

    public string GetFormattedText(string key, string language, params object[] args) =>
        GetText(key, language, args);

    /// <summary>Saved language if supported, otherwise the operating system UI language.</summary>
    public static string DetectSystemLanguage() => ResolveLanguage(SettingsService.Current.Language);
}
