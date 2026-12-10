# Política de Seguridad — USBAnywhere Server

🌐 **Idioma / Language:** [English](SECURITY.md) | **Español**

## Versiones Soportadas

| Versión | Soportada | Estado |
| --- | --- | --- |
| 3.5.7 | Sí | Última versión estable |
| 3.4.x | Sí | Estable activa |
| < 3.4 | No | Sin soporte |

## Modelo de Seguridad
- **Servidor Windows**: Las reglas de firewall para USB/IP (`TCP 3240`), descubrimiento/control (`UDP/TCP 3241`) y TLS 1.3 con certificado fijado (`TCP 3243`) se limitan a los perfiles Privado/Dominio y al `BindAddress` opcional, con lista blanca de IPs, bloqueo del código `PAIR` de 6 dígitos (5 intentos / TTL de 5 min) y validación de entrada con `SecurityHelper.IsValidBusId()`.
- **Servidor macOS**: Usa `IOKit.framework` / `IOUSBHost` en espacio de usuario de Apple sin extensiones de kernel `.kext` de terceros, además de limitar por `BindAddress`, lista opcional de IPs permitidas y verificación de `control_token` en `ControlServer.swift`.
- **Servidor Linux**: `usbanywhere-ctl` restringe el `PAIR_CREATE` remoto a loopback salvo que se defina `control_token`, guarda el estado de emparejamiento con permisos `0o600` y admite `allowed_ips` y verificación HMAC de `control_token` en tiempo constante en TCP `3241`.
- **Actualizador Fail-Closed**: Verifica el `SHA256SUMS.txt` del instalador por HTTPS antes de ejecutarlo.

## Notificar una Vulnerabilidad
Notifica las vulnerabilidades de forma privada mediante [GitHub Security Advisories](https://github.com/oscarlosu-lab/USBAnywhere-Server/security/advisories/new) en lugar de abrir una issue pública.
