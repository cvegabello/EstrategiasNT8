# Ficha Técnica - Equipo Dumbo v5.2 (Micro MES & ES - "Puerto Estricto y Relevos Ágiles")

Esta versión consolida los aprendizajes de las sesiones de alta volatilidad y cascadas profundas (19 de Noviembre), introduciendo el **Puerto Estricto Total**, **Relevos Ágiles con 1 barra de descanso**, **Trailing Escudo a $20 USD** y **Cuarentena de Saciedad activa de 2 minutos**.

---

## 1. Novedades y Ajustes Clave v5.2

### A. Regla de Puerto Estricto Total (Barra 100% Sumergida):
* **Problema anterior:** Con que una mechita de la vela tocara o penetrara por 1 tick la Banda Azul exterior, se consideraba que el precio había "entrado al canal", permitiendo disparos de T1 en fondos agotados al salir de la cuarentena.
* **Solución v5.2:** La barra completa debe estar **100% adentro del canal**:
  $$\text{High}[0] \le \text{triggerUpper} \quad \text{y} \quad \text{Low}[0] \ge \text{triggerLower}$$
  Si la vela tiene mechas que sobresalen de las bandas, **NO cuenta**. El precio debe entrar por completo al muelle.

### B. Blindaje de Cuarentena (2 minutos):
* Durante los 2 minutos de cuarentena tras una campaña o Stop Loss:
  * Las banderas de puerto se congelan en `false`.
  * Los contadores de velas flotando se resetean a `0`.
  * Nada de lo que ocurra durante la cuarentena puede armar la pistola. Al terminar el tiempo, el precio debe ingresar físicamente de cero al canal.

### C. Relevos Ágiles (Descanso = 1 barra):
* Se reduce `RelayCooldownBars` de 3 barras a **1 barra**.
* No tiene sentido esperar 3 barras artificiales si el algoritmo ya evalúa pacientemente que la micro-tendencia TEMA 9 y la distancia exterior sigan a favor.

### D. Trailing Escudo T4+ a $20 USD:
* Se calibra `Ticket4PlusTrailingSlDollars` a **$20.0 USD** (16 ticks = 4.0 puntos en MES / auto-escala a $200 en ES).
* Da el respiro adecuado para que los goteros profundos no se asfixien con el ruido de 8 ticks, persiguiendo al precio y protegiendo el botín en Break-Even y ganancias a medida que avanza.

---

## 2. Parámetros Default en NinjaTrader 8 (v5.2)

* **Versión:** `v5.2`
* **Grupo "07. Campaña Relevos: Distancias Exteriores":**
  * `Barras de Descanso entre Relevos`: **1 barra**
* **Grupo "08. Opción B: Salto Escalonado de Stop Loss":**
  * `T4+ Trailing SL Escudo ($ USD)`: **20.0**
* **Grupo "09. Gestión de Seguridad y Cuarentena":**
  * `Minutos Cuarentena de Saciedad`: **2 minutos**
