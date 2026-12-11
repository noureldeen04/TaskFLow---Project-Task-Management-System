
document.addEventListener("DOMContentLoaded", () => {
    const menu = document.getElementById("tf-notification-menu");
    const toggle = document.getElementById("tf-notification-toggle");
    const dropdown = document.getElementById("tf-notification-dropdown");
    const notificationList = document.getElementById("tf-notification-list");
    const dot = document.getElementById("tf-notification-dot");
    const unreadLabel = document.getElementById("tf-notification-unread-label");

    if (!menu || !toggle || !dropdown || !notificationList) return;

    function getUnreadCount() {
        return Number(toggle.dataset.unreadCount) || 0;
    }

    function updateUnreadCount(count) {
        count = Math.max(0, count);

        toggle.dataset.unreadCount = String(count);

        if (dot) {
            dot.hidden = count === 0;
            dot.textContent = count > 99 ? "99+" : String(count);
            dot.setAttribute("aria-label", `${count} unread notifications`);
        }

        if (unreadLabel) {
            unreadLabel.hidden = count === 0;
            unreadLabel.textContent = count > 0 ? `${count} unread` : "";
        }
    }

    function closeDropdown() {
        dropdown.hidden = true;
        toggle.setAttribute("aria-expanded", "false");
    }

    toggle.addEventListener("click", () => {
        if (getUnreadCount() === 0) {
            window.location.href = toggle.dataset.indexUrl;
            return;
        }

        const isOpen = !dropdown.hidden;
        dropdown.hidden = isOpen;
        toggle.setAttribute("aria-expanded", String(!isOpen));
    });

    document.addEventListener("click", (event) => {
        if (!menu.contains(event.target)) {
            closeDropdown();
        }
    });

    document.addEventListener("keydown", (event) => {
        if (event.key === "Escape") {
            closeDropdown();
        }
    });

    function addNotification(notification) {
        if (!notification || notification.id == null) return;

        // Avoid adding the same notification more than once.
        if (notificationList.querySelector(
            `[data-notification-id="${CSS.escape(String(notification.id))}"]`
        )) {
            return;
        }

        const emptyMessage = document.getElementById("tf-notification-empty");
        if (emptyMessage) {
            emptyMessage.remove();
        }

        const item = document.createElement("a");
        item.className = "tf-notification-item unread";
        const openUrlTemplate = toggle.dataset.openUrlTemplate;

        item.href = openUrlTemplate
          ? openUrlTemplate.replace("__id__", encodeURIComponent(notification.id))
          : toggle.dataset.indexUrl;
        item.addEventListener("click", () => {
        item.classList.remove("unread");
        });
        item.dataset.notificationId = notification.id;

        const title = document.createElement("strong");
        title.textContent = notification.title || "Notification";

        const message = document.createElement("span");
        message.textContent = notification.message || "";

        const date = document.createElement("small");
        const createdAt = new Date(notification.createdAt);

        date.textContent = Number.isNaN(createdAt.getTime())
            ? ""
            : createdAt.toLocaleString([], {
                day: "2-digit",
                month: "short",
                hour: "numeric",
                minute: "2-digit"
            });

        item.append(title, message, date);
        notificationList.prepend(item);

        updateUnreadCount(getUnreadCount() + 1);
    }

    if (!window.signalR) {
        console.error("SignalR JavaScript client was not loaded.");
        return;
    }

    const connection = new signalR.HubConnectionBuilder()
        .withUrl("/notificationHub")
        .withAutomaticReconnect()
        .build();

    connection.on("ReceiveNotification", (notification) => {
        addNotification(notification);
    });

    async function startConnection() {
        try {
            await connection.start();
            console.log("Notification SignalR connected.");
        } catch (error) {
            console.error("SignalR connection failed:", error);
            setTimeout(startConnection, 5000);
        }
    }

    startConnection();
});
