# Ficha Técnica - Equipo Dumbo v5.2 (Micro MES & ES - "Puerto Estricto y Relevos Pacientes")

Esta versión consolida los aprendizajes de las sesiones de alta volatilidad y cascadas profundas (19 de Noviembre), introduciendo el **Puerto Estricto Total**, **Relevos Pacientes (3 barras de descanso táctico - Filtro de Resorte)**, **Trailing Escudo a $20 USD** y **Cuarentena de Saciedad activa de 2 minutos**.

---

## 1. Novedades y Ajustes Clave v5.2

### A. Regla de Puerto Flexible (Mínimo 50% de la Vela Adentro del Canal):
* **Problema resuelto:** Con que una mechita de la vela tocara o penetrara por 1 tick la Banda Azul exterior, se consideraba que el precio había "entrado al canal", permitiendo disparos de T1 en fondos agotados al salir de la cuarentena. Pero exigir el 100% de la barra sumergida podía resultar excesivamente rígido ante mechas menores.
* **Solución v5.2:** La vela debe tener **al menos el 50% de su rango sumergido adentro de la Banda Azul**:
  $$\text{Porcentaje Adentro} = \frac{\text{Rango dentro del canal}}{\text{High}[0] - \text{Low}[0]} \ge 50\%$$
* Configurable en propiedades mediante `MinBarPctInsideChannel` (por defecto: 50.0%). Elimina los toques de mecha (<20%) pero admite barras que penetran con solidez el muelle.

### B. Blindaje de Cuarentena (2 minutos):
* Durante los 2 minutos de cuarentena tras una campaña o Stop Loss:
  * Las banderas de puerto se congelan en `false`.
  * Los contadores de velas flotando se resetean a `0`.
  * Nada de lo que ocurra durante la cuarentena puede armar la pistola. Al terminar el tiempo, el precio debe ingresar físicamente de cero al canal.

### C. Relevos Pacientes con Filtro de Resorte Post-TP (Descanso = 3 barras):
* **Hallazgo empírico comprobado:** Con 1 barra de descanso, tras cobrar TP el bot disparaba en la punta del agotamiento/resorte, comiéndose un SL de -$35.05 USD a las 10:25 AM. Con **3 barras de descanso**, el bot deja que el resorte salte, la micro-tendencia se dobla y **evita la entrada falsa**, mejorando el Win Rate y reduciendo comisiones.
* **Estándar Oficial:** `RelayCooldownBars = 3`.

### D. Trailing Escudo T4+ a $20 USD:
* Se calibra `Ticket4PlusTrailingSlDollars` a **$20.0 USD** (16 ticks = 4.0 puntos en MES / auto-escala a $200 en ES).
* Da el respiro adecuado para que los goteros profundos no se asfixien con el ruido de 8 ticks, persiguiendo al precio y protegiendo el botín en Break-Even y ganancias a medida que avanza.

---

## 2. Parámetros Default en NinjaTrader 8 (v5.2)

* **Versión:** `v5.2`
* **Grupo "07. Campaña Relevos: Distancias Exteriores":**
  * `Barras de Descanso entre Relevos`: **3 barras** (Filtro de Resorte Post-TP)
* **Grupo "08. Opción B: Salto Escalonado de Stop Loss":**
  * `T4+ Trailing SL Escudo ($ USD)`: **20.0**
* **Grupo "09. Gestión de Seguridad y Cuarentena":**
  * `Minutos Cuarentena de Saciedad`: **2 minutos**
