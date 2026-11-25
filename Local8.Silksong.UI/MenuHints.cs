using System;
using System.Collections.Generic;

namespace Local8.Silksong.UI;

internal static class MenuHints
{
	private static readonly Dictionary<string, string> Help = new Dictionary<string, string>(StringComparer.Ordinal)
	{
		["Resumen"] = "Elige el dispositivo y prepara la incorporación de esta Hornet.",
		["Controles"] = "Asigna teclado, ratón o mando a esta Hornet. Los cambios se guardan al aplicar.",
		["Aspecto"] = "Cambia el nombre y los colores de esta Hornet sin modificar a las demás.",
		["Equipo"] = "Consulta y prepara el blasón y las herramientas de esta Hornet.",
		["Cámara"] = "Ajusta cómo se encuadra al grupo, el zoom y la suavidad del seguimiento.",
		["Interfaz"] = "Ajusta los HUD, los nombres, los avisos y los sonidos del grupo.",
		["Ajustes"] = "Elige la dificultad y ajusta rescates, recuperación y espera en las salidas.",
		["Informes"] = "Guarda el contexto de la sala y abre los registros para investigar un fallo.",
		["Equipo del grupo"] = "Abre el equipo simultáneo de las Hornets. Disponible después de cargar la partida.",
		["Jugar en cooperativo"] = "Prepara jugadores, mandos y controles antes de entrar. También puedes abrir este menú con F8 durante la partida.",
		["Unirse con teclado y ratón"] = "Añade esta plaza con un perfil propio de teclado y ratón. Revisa sus teclas para evitar conflictos.",
		["Configurar controles antes de unirse"] = "Edita las asignaciones de esta plaza antes de incorporar su personaje.",
		["Nombre y colores"] = "Abre el nombre, el color de la capa y el color del HUD de esta Hornet.",
		["Asignar controles"] = "Edita las dos asignaciones disponibles para cada acción de esta Hornet.",
		["Cambiar dispositivo"] = "Libera el dispositivo de esta plaza para elegir otro teclado o mando.",
		["Aplicar cambios"] = "Guarda este perfil. Las otras Hornets conservan sus propias asignaciones.",
		["Descartar cambios"] = "Vuelve al perfil guardado sin aplicar las asignaciones pendientes.",
		["Seguir editando"] = "Cierra este aviso y conserva los cambios pendientes en el editor.",
		["Abrir teclado de P1"] = "Abre la pantalla nativa de teclado del jugador principal.",
		["Abrir mando de P1"] = "Abre la pantalla nativa de mando del jugador principal.",
		["Automático · mandos libres"] = "P1 puede usar un mando libre. Los reservados para otros jugadores quedan excluidos.",
		["Activar colores de tela para el grupo"] = "Aplica los colores personales a las capas. Las sombras y los efectos nativos conservan su tratamiento.",
		["Conservar la tela roja del juego"] = "Esta Hornet mantiene el color de capa del juego aunque cambies su HUD.",
		["Usar el mismo color en tela e interfaz"] = "Vincula el color de la capa al del HUD y el nombre de esta Hornet.",
		["Intensidad del color"] = "Regula cuánto se aplica el color elegido sobre la capa.",
		["Activar rescate con hilo de seda"] = "Permite viajar hacia un compañero con el control de rescate de cada jugador.",
		["Velocidad máxima del hilo"] = "Limita la velocidad del rescate, incluido el acercamiento final. El vuelo acelera progresivamente.",
		["Duración máxima del vuelo"] = "Tiempo para dirigir el vuelo antes de elegir un compañero automáticamente. La llegada conserva su límite de velocidad.",
		["Espera al perder toda la vida"] = "Segundos de juego antes de buscar un lugar seguro para recuperar al compañero caído.",
		["Espera tras caer en un peligro"] = "Pausa breve antes de volver al punto personal después de pinchos u otra trampa.",
		["Tiempo de espera en la salida"] = "Da tiempo a que el grupo se una a una salida antes de resolver el destino.",
		["Capturar informe de esta sala"] = "Guarda un diagnóstico con el estado y los registros recientes de P1–P8.",
		["Abrir carpeta de informes"] = "Abre la carpeta que contiene los diagnósticos y el historial del mod.",
		["Guardar historial automático de la partida"] = "Registra acciones y cambios del juego en un historial limitado para investigar errores.",
		["Fácil"] = "El grupo conserva más daño.",
		["Normal"] = "Una reducción intermedia del daño de cada jugador.",
		["Difícil"] = "Cada jugador hace menos daño que en Normal.",
		["Experto"] = "El daño de un jugador se reparte entre todo el grupo.",
		["Restaurar dificultad normal"] = "Vuelve a Normal y activa el ajuste según jugadores vivos.",
		["Seguir al grupo"] = "Mantiene a las Hornets en el encuadre. Al desactivarlo, la cámara nativa sigue a P1.",
		["Alejar para mantener al grupo visible"] = "Permite alejar la cámara cuando los compañeros se separan, dentro de los límites de la sala.",
		["Máximo alejamiento"] = "Limita cuánto puede alejarse la cámara para mostrar al grupo.",
		["Suavizado de seguimiento"] = "Aumenta el tiempo que tarda la cámara en acompañar al grupo; un valor menor responde más deprisa.",
		["Estabilidad frente a animaciones"] = "Filtra las pequeñas oscilaciones de los cuerpos y los cambios continuos de zoom.",
		["Margen horizontal"] = "Reserva espacio a los lados del grupo antes de ajustar el encuadre.",
		["Margen vertical"] = "Reserva espacio encima y debajo del grupo antes de ajustar el encuadre.",
		["Restaurar ajustes de cámara"] = "Restablece el seguimiento, el zoom y los márgenes de la cámara compartida.",
		["HUD"] = "Muestra la distribución, el tamaño y la información de los HUD personales.",
		["Jugadores"] = "Elige cómo identificar a las Hornets dentro y fuera de cámara.",
		["Avisos y sonido"] = "Configura los avisos de conexión e interacción y los sonidos del menú.",
		["Mostrar el HUD del grupo"] = "Muestra la vida, la seda y las herramientas de cada jugador.",
		["Tamaño del HUD"] = "Cambia el tamaño de todos los HUD del grupo.",
		["Arriba, centrado"] = "Coloca los HUD junto al borde superior de la pantalla.",
		["Abajo, centrado"] = "Coloca los HUD junto al borde inferior de la pantalla.",
		["Hasta cuatro por fila"] = "Reparte los HUD en dos filas cuando hay más de cuatro jugadores.",
		["Todos en una fila"] = "Mantiene todos los HUD juntos en una sola fila.",
		["Herramientas activas y usos restantes"] = "Añade las herramientas equipadas y sus usos al HUD de cada Hornet.",
		["Cantidad de seda bajo el carrete"] = "Muestra la cantidad de seda con números bajo cada carrete.",
		["Nombres sobre P1–P8"] = "Muestra una etiqueta anclada encima del cuerpo de cada Hornet.",
		["Añadir vida y seda a los nombres"] = "Añade información de vida y seda a las etiquetas sobre los personajes.",
		["Indicar compañeros fuera de cámara"] = "Muestra indicadores para localizar a los compañeros que han salido del encuadre.",
		["Color propio en la tela de P1–P8"] = "Aplica los colores de capa elegidos en Aspecto para cada Hornet.",
		["Avisos de conexión y ayudas de rescate"] = "Muestra las incorporaciones del grupo y las ayudas para activar el rescate.",
		["Avisos de interacción de los invitados"] = "Muestra a los invitados su aviso de interacción y su propia tecla o botón.",
		["Sonidos del juego al manejar F8"] = "Reproduce sonidos de selección, confirmación y vuelta al usar el menú del mod.",
		["Restaurar ajustes de interfaz"] = "Restablece los HUD, las etiquetas y los avisos del grupo.",
		["Una luz ambiental compartida"] = "Evita que la luz ambiental se sume al juntar varios personajes.",
		["Repartir intensidad entre las Hornets"] = "Reparte la intensidad de luz ambiental entre los cuerpos del grupo.",
		["Esperar al grupo antes de cambiar de sala"] = "Abre una espera al salir. Gana el destino con más jugadores; en empate, la primera propuesta.",
		["Espera máxima de salida"] = "Tiempo máximo para reunirse en una salida. Si todos llegan, el cambio es inmediato.",
		["Cancelar la espera del grupo"] = "Cancela las propuestas actuales de salida y permite elegir otra puerta.",
		["Vibración independiente por mando"] = "Envía los efectos personales al mando de su dueño y comparte los efectos del entorno.",
		["Intensidad de vibración"] = "Ajusta la fuerza de vibración respetando la opción nativa del juego.",
		["Revivir solo con banco o curación sobrante"] = "Al perder todas las máscaras, hace falta que un compañero se siente en un banco o le sobren máscaras al curarse con seda.",
		["Protección al reaparecer"] = "Duración de la protección temporal de daño después de recuperar al personaje.",
		["Mantener para activar"] = "Tiempo que debes mantener pulsado el control de rescate para comenzar el vuelo.",
		["Espera entre rescates"] = "Tiempo mínimo antes de poder activar otro rescate.",
		["Restaurar ajustes de rescate"] = "Restablece la activación, la velocidad y los tiempos de rescate."
	};

	internal static string For(string id, string label)
	{
		if (Help.TryGetValue(label, out string value))
		{
			return value;
		}
		if (id.StartsWith("player:", StringComparison.Ordinal))
		{
			return "Selecciona esta Hornet para editar su dispositivo, sus controles, su aspecto o su equipo.";
		}
		if (id == "panel:close")
		{
			return "Cierra el menú. Si hay controles sin guardar, puedes aplicarlos o descartarlos antes de continuar.";
		}
		if (id.StartsWith("clear:", StringComparison.Ordinal))
		{
			return "Quita las asignaciones de esta acción. Aplica los cambios para guardar el perfil.";
		}
		if (id.StartsWith("bind:", StringComparison.Ordinal))
		{
			return "Selecciona esta casilla y pulsa una tecla, botón de ratón o mando. Escape cancela la asignación.";
		}
		if (id.StartsWith("color:", StringComparison.Ordinal))
		{
			return "Aplica este color a la capa o al HUD que estás editando.";
		}
		if (label.StartsWith("Volver a ", StringComparison.Ordinal))
		{
			return Help["Resumen"];
		}
		return "Selecciona para abrir esta opción o modificar su valor. Puedes usar el ratón, el teclado o el mando.";
	}
}
