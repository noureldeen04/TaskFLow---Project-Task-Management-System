(() => {
    const bell = document.querySelector('[data-notification-hub]');
    if (!bell || !window.signalR) return;

    const connection = new window.signalR.HubConnectionBuilder()
        .withUrl(bell.dataset.notificationHub)
        .withAutomaticReconnect()
        .build();

    connection.on('ReceiveNotification', () => {
        let dot = bell.querySelector('.tf-notification-dot');
        if (!dot) return;
        const current = Number(dot.textContent) || 0;
        const next = current + 1;
        dot.textContent = next > 99 ? "99+" : String(next);
        dot.hidden = false;
        bell.setAttribute('aria-label', `${next} unread notifications`);
    });

    connection.start().catch(() => {
        // Persisted notifications are still available on the notification page.
    });
})();