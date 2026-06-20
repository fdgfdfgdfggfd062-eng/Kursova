import { initAttachmentMenu } from './attachmentMenu.js';
const SERVER_URL = "http://178.104.43.126";
let hubConnection = null;
let myId = null;
let token = "";
let currentChat = null;
let myChats = [];
let regPhone = "";
let regPass = "";
let isCurrentTargetBlocked = false;
let activeNotification = null; // ДОБАВЛЯЕМ ЭТУ СТРОЧКУ

// ПЕРЕМЕННЫЕ ДЛЯ КОНТЕКСТНОГО МЕНЮ
let contextMenuTargetId = null;
let contextMenuTargetName = null;
let isCtxTargetBlocked = false;
let isCtxMuted = false; 

const panels = {
    login: document.getElementById('panel-login'),
    register: document.getElementById('panel-register'),
    confirmPass: document.getElementById('panel-confirm-pass'),
    verify: document.getElementById('panel-verify'),
    setUsername: document.getElementById('panel-set-username'),
    main: document.getElementById('panel-main')
};
const authContainer = document.getElementById('auth-container');

function switchPanel(name) {
    hideErrors();
    if (name === 'main') { authContainer.style.display = 'none'; } 
    else { authContainer.style.display = 'block'; }
    Object.keys(panels).forEach(k => panels[k].classList.toggle('active', k === name));
}

function hideErrors() {
    document.querySelectorAll('.error-text').forEach(e => { e.innerText = ''; e.style.display = 'none'; });
}

function showError(id, msg) {
    const el = document.getElementById(id);
    if (el) { el.innerText = msg; el.style.display = 'block'; }
}

async function request(path, method = 'GET', body = null) {
    const options = { method, headers: { 'Content-Type': 'application/json' } };
    if (token) options.headers['Authorization'] = `Bearer ${token}`;
    if (body) options.body = JSON.stringify(body);
    const res = await fetch(`${SERVER_URL}${path}`, options);
    if (!res.ok) {
        let err = `Помилка сервера: ${res.status}`;
        try { const d = await res.json(); if (d.Message || d.message) err = d.Message || d.message; } catch { const t = await res.text(); if (t) err = t; }
        throw new Error(err);
    }
    return res.status === 204 ? null : res.json();
}

function normalizePhone(raw) {
    let digits = raw.replace(/\D/g, "");
    if (digits.startsWith("380")) digits = digits.slice(3);
    return digits.length === 9 ? "+380" + digits : "";
}

function parseUtcDate(dateStr) {
    if (!dateStr) return new Date();
    if (typeof dateStr === 'string' && !dateStr.endsWith('Z') && !dateStr.match(/[+-]\d\d:\d\d$/)) {
        dateStr += 'Z';
    }
    return new Date(dateStr);
}

function formatTime(dateStr) {
    if (!dateStr) return "00:00";
    const d = parseUtcDate(dateStr);
    if (isNaN(d)) return "00:00";
    return d.toLocaleTimeString('uk-UA', { timeZone: 'Europe/Kyiv', hour: '2-digit', minute: '2-digit' });
}

function formatLastSeen(dateStr) {
    if (!dateStr) return "нещодавно";
    const d = parseUtcDate(dateStr);
    if (isNaN(d)) return "нещодавно";
    return d.toLocaleString('uk-UA', { timeZone: 'Europe/Kyiv', day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' });
}

function formatMessagePreview(text) {
    if (!text) return "Немає повідомлень";
    if (text.includes('/uploads/')) {
        const ext = text.split('.').pop().toLowerCase();
        if (['jpg', 'jpeg', 'png', 'gif', 'webp'].includes(ext)) return "🖼️ Фото";
        if (['mp4', 'webm', 'ogg', 'mov'].includes(ext)) return "🎥 Відео";
        return "📎 Файл";
    }
    return text;
}

// --- СИСТЕМНЫЕ УВЕДОМЛЕНИЯ И ЗВУК (НАДЕЖНАЯ ВЕРСИЯ ДЛЯ .EXE) ---
async function showNotification(senderName, text) {
    const title = `Нове повідомлення від ${senderName}`;
    const body = formatMessagePreview(text);

    // 1. ПРОИГРЫВАЕМ ЗВУК (Слеш в начале гарантирует, что файл всегда ищется в корне)
    try {
        const audio = new Audio('/notify.mp3');
        audio.play().catch(err => console.log("Помилка відтворення звуку: ", err));
    } catch (e) { console.error(e); }

    // 2. ВЫЗЫВАЕМ ЖЕЛЕЗОБЕТОННОЕ УВЕДОМЛЕНИЕ TAURI
    try {
        if (window.__TAURI__ && window.__TAURI__.notification) {
            const { isPermissionGranted, requestPermission, sendNotification } = window.__TAURI__.notification;
            
            // Проверяем права
            let permissionGranted = await isPermissionGranted();
            if (!permissionGranted) {
                permissionGranted = (await requestPermission()) === 'granted';
            }
            
            if (permissionGranted) {
                // ВАЖНО: Мы убрали параметр icon! 
                // Tauri сам подставит твою скомпилированную иконку приложения (молнию).
                // Передача относительных файлов сюда крашит уведомления в .exe!
                sendNotification({ 
                    title: title, 
                    body: body 
                });
            }
        } else if ("Notification" in window) {
            // Резервный вариант, если вдруг открыто просто в браузере
            if (Notification.permission === "granted") {
                const n = new Notification(title, { body: body });
                setTimeout(() => n.close(), 5000);
            }
        }
    } catch (e) { console.error("Помилка виклику сповіщення:", e); }
}

function updateOnlineStatusUI(isOnline, lastSeenUtc) {
    const statusText = isOnline ? "онлайн" : `був(ла) в мережі ${formatLastSeen(lastSeenUtc)}`;
    const statusColor = isOnline ? "#3DDC84" : "#8B96A7";
    const headerStatus = document.getElementById('current-chat-status');
    if (headerStatus) {
        headerStatus.innerText = statusText;
        headerStatus.style.color = statusColor;
    }
    const profileStatus = document.getElementById('profile-card-status');
    if (profileStatus) {
        profileStatus.innerText = statusText;
        profileStatus.style.color = statusColor;
    }
}

async function initSession(id, username, phone, t, avatarUrl, hidePhone = false) {
    myId = id; 
    token = t; 
    localStorage.setItem('token', t);
    document.getElementById('drawer-username').innerText = "@" + username;
    document.getElementById('drawer-phone').innerText = phone;
    const togglePhone = document.getElementById('toggle-hide-phone');
    if (togglePhone) togglePhone.checked = !!hidePhone;
    const myAvatarElem = document.getElementById('my-avatar-large');
    if (avatarUrl && myAvatarElem) {
        myAvatarElem.style.backgroundImage = `url('${avatarUrl}')`;
        myAvatarElem.style.backgroundSize = 'cover';
        myAvatarElem.style.backgroundPosition = 'center';
        myAvatarElem.innerText = ""; 
    }
    await ensureHubConnected();
    await loadChats();
    switchPanel('main');
}

async function ensureHubConnected() {
    if (hubConnection && hubConnection.state === "Connected") return;
    hubConnection = new signalR.HubConnectionBuilder()
        .withUrl(`${SERVER_URL}/chat`, { accessTokenFactory: () => token })
        .withAutomaticReconnect().build();
        
    hubConnection.on("ReceiveMessage", (msgId, fromId, toId, text, createdAtUtc, isRead) => { 
        handleMsg(msgId, fromId, toId, text, createdAtUtc, isRead); 
    });
    
    hubConnection.on("UserStatusChanged", (userId, isOnline, lastSeenUtc) => {
        const chat = myChats.find(c => (c.targetUserId || c.TargetUserId) === userId);
        if (chat) {
            chat.IsOnline = isOnline; chat.isOnline = isOnline; 
            chat.LastSeenUtc = lastSeenUtc; chat.lastSeenUtc = lastSeenUtc; 
        }
        if (currentChat && (currentChat.targetUserId || currentChat.TargetUserId) === userId) {
            updateOnlineStatusUI(isOnline, lastSeenUtc);
        }
    });
    hubConnection.on("UserAvatarChanged", (userId, newAvatarUrl) => {
        const chat = myChats.find(c => (c.targetUserId || c.TargetUserId) === userId);
        if (chat) chat.targetAvatarUrl = newAvatarUrl;
        if (currentChat && (currentChat.targetUserId || currentChat.TargetUserId) === userId) {
            document.getElementById('current-chat-avatar').style.backgroundImage = `url('${newAvatarUrl}')`;
            document.getElementById('profile-card-avatar').style.backgroundImage = `url('${newAvatarUrl}')`;
            document.getElementById('current-chat-avatar').innerText = '';
            document.getElementById('profile-card-avatar').innerText = '';
        }
        renderChats(); 
    });

    hubConnection.on("UserNameChanged", (userId, newUsername) => {
        const chat = myChats.find(c => (c.targetUserId || c.TargetUserId) === userId);
        if (chat) chat.targetUsername = newUsername;
        if (currentChat && (currentChat.targetUserId || currentChat.TargetUserId) === userId) {
            document.getElementById('current-chat-name').innerText = newUsername;
            document.getElementById('profile-card-name').innerText = newUsername;
            document.getElementById('profile-card-username').innerText = "@" + newUsername.toLowerCase();
        }
        renderChats();
    });

    hubConnection.on("UserPrivacyChanged", (userId, isHidden, newPhoneStr) => {
        const chat = myChats.find(c => (c.targetUserId || c.TargetUserId) === userId);
        if (chat) chat.targetPhone = newPhoneStr;
        if (currentChat && (currentChat.targetUserId || currentChat.TargetUserId) === userId) {
            const phoneEl = document.getElementById('profile-card-phone');
            if (phoneEl) phoneEl.innerText = newPhoneStr;
        }
    });

    hubConnection.on("MessagesMarkedAsRead", (readerId) => {
        const chat = myChats.find(c => (c.targetUserId || c.TargetUserId) === readerId);
        if (chat && chat.messages) chat.messages.forEach(m => m.isRead = true);
        if (currentChat && (currentChat.targetUserId || currentChat.TargetUserId) === readerId) {
            document.querySelectorAll('.msg-row.mine .msg-tick-icon').forEach(el => {
                el.src = './icons/odnagalochka.png'; 
            });
        }
    });

    try { await hubConnection.start(); } catch (e) { console.error(e); }
}

async function loadChats() {
    try {
        const chats = await request('/my-chats');
        myChats = chats || [];
        renderChats();
        if (myChats.length > 0 && !currentChat) openChat(myChats[0]);
    } catch (e) { console.error(e); }
}

function handleMsg(msgId, fromId, toId, text, createdAtUtc, isRead) {
    const otherId = fromId === myId ? toId : fromId;
    let chat = myChats.find(c => (c.targetUserId || c.TargetUserId) === otherId);
    
    if (!chat) {
        chat = { targetUserId: otherId, targetUsername: `Користувач`, lastMessage: text, messages: [], unreadCount: 0 };
        myChats.unshift(chat);
    }
    
    if (!chat.messages) chat.messages = [];
    if (chat.messages.some(m => (m.id || m.Id) === msgId)) return;
    
    const newMsg = { id: msgId, text: text, time: formatTime(createdAtUtc), isMine: fromId === myId, isRead: isRead || false };
    chat.messages.push(newMsg); 
    chat.lastMessage = text;
    chat.lastMessageTime = createdAtUtc; // Сохраняем время для сортировки
    
    const curId = currentChat ? (currentChat.targetUserId || currentChat.TargetUserId) : null;
    
    if (curId === otherId) {
        renderBubble(newMsg.text, newMsg.time, newMsg.isMine, newMsg.isRead);
        if (fromId !== myId && document.hasFocus()) {
            // Чат открыт и мы на него смотрим — сразу помечаем прочитанным
            hubConnection.invoke("MarkAsRead", fromId).catch(console.error);
        } else if (fromId !== myId && !document.hasFocus()) {
            // Чат открыт, но окно свернуто — плюсуем счетчик и кидаем пуш
            chat.unreadCount = (chat.unreadCount || chat.UnreadCount || 0) + 1;
            showNotification(chat.targetUsername || chat.TargetUsername, text);
        }
    } else {
        // Чат не открыт — плюсуем счетчик и кидаем пуш
        if (fromId !== myId) {
            chat.unreadCount = (chat.unreadCount || chat.UnreadCount || 0) + 1;
            showNotification(chat.targetUsername || chat.TargetUsername, text);
        }
    }
    
    // Перемещаем чат с новым сообщением на самый верх списка
    myChats.sort((a, b) => {
        const tA = new Date(a.lastMessageTime || a.LastMessageTime || 0).getTime();
        const tB = new Date(b.lastMessageTime || b.LastMessageTime || 0).getTime();
        return tB - tA;
    });
    
    renderChats();
}

document.addEventListener('click', () => {
    document.getElementById('chat-context-menu').classList.remove('active');
});

function renderChats(source = null) {
    const container = document.getElementById('chat-list-container');
    container.innerHTML = '';
    (source || myChats).forEach(chat => {
        const id = chat.targetUserId || chat.TargetUserId;
        const name = chat.targetUsername || chat.TargetUsername || "Unknown";
        const last = chat.lastMessage || chat.LastMessage || "Немає повідомлень";
        const timeUtc = chat.lastMessageTime || chat.LastMessageTime;
        const unread = chat.unreadCount || chat.UnreadCount || 0;
        
        const active = currentChat && (currentChat.targetUserId || currentChat.TargetUserId) === id;
        const avatarUrl = chat.targetAvatarUrl || chat.TargetAvatarUrl; 
        
        const timeStr = timeUtc ? formatTime(timeUtc) : "";
        const badgeHtml = unread > 0 ? `<div class="chat-row-badge">${unread}</div>` : '';
        
        const row = document.createElement('div');
        row.className = 'chat-row';
        if (active) row.style.background = 'rgba(22, 33, 49, 1)';
        
        const avatarStyle = avatarUrl ? `background-image: url('${avatarUrl}'); background-size: cover; background-position: center;` : `background: #2E8BFF;`;
        
        row.innerHTML = `
            <div class="avatar" style="${avatarStyle}">${avatarUrl ? '' : name.charAt(0).toUpperCase()}</div>
            <div class="chat-row-info">
                <div class="chat-row-header">
                    <div class="chat-row-name">${name}</div>
                    <div class="chat-row-time">${timeStr}</div>
                </div>
                <div class="chat-row-bottom">
                    <div class="chat-row-msg">${formatMessagePreview(last)}</div>
                    ${badgeHtml}
                </div>
            </div>`;
        
        row.onclick = () => openChat(chat);

        row.oncontextmenu = async (e) => {
            e.preventDefault();
            contextMenuTargetId = id;
            contextMenuTargetName = name;
            
            try {
                const state = await request(`/check-block?targetId=${id}`);
                isCtxTargetBlocked = state.didIBlock || state.DidIBlock || false;
                const blockText = document.getElementById('ctx-block-text');
                const blockIcon = document.getElementById('ctx-block-icon');
                if (isCtxTargetBlocked) {
                    blockText.innerText = "Розблокувати";
                    blockIcon.src = "./icons/rozblokuvati.png";
                } else {
                    blockText.innerText = "Заблокувати";
                    blockIcon.src = "./icons/zablokuvati.png";
                }
            } catch (err) { console.error(err); }

            const ctxMenu = document.getElementById('chat-context-menu');
            ctxMenu.style.top = `${e.clientY}px`;
            ctxMenu.style.left = `${e.clientX}px`;
            ctxMenu.classList.add('active');
        };

        container.appendChild(row);
    });
}

document.getElementById('ctx-mute').onclick = () => {
    isCtxMuted = !isCtxMuted;
    document.getElementById('ctx-mute-text').innerText = isCtxMuted ? "Включити повідомлення" : "Виключити повідомлення";
    document.getElementById('ctx-mute-icon').src = isCtxMuted ? "./icons/onpovidomlenya.png" : "./icons/offpovidomlenya.png";
};

document.getElementById('ctx-block').onclick = async () => {
    if (!contextMenuTargetId) return;
    const endpoint = isCtxTargetBlocked ? "/unblock" : "/block";
    try {
        await request(endpoint, 'POST', { TargetUserId: contextMenuTargetId });
        if (currentChat && (currentChat.targetUserId || currentChat.TargetUserId) === contextMenuTargetId) {
            isCurrentTargetBlocked = !isCtxTargetBlocked;
            document.getElementById('btn-block-user').innerText = isCurrentTargetBlocked ? "Розблокувати" : "Заблокувати";
        }
    } catch (e) { alert(e.message); }
};

const popupDeleteChat = document.getElementById('popup-delete-chat');
document.getElementById('ctx-delete').onclick = () => {
    if (!contextMenuTargetId) return;
    document.getElementById('delete-for-everyone-label').innerText = `Також видалити для ${contextMenuTargetName}`;
    document.getElementById('delete-for-everyone').checked = false;
    document.getElementById('overlay-dark').classList.add('active');
    popupDeleteChat.classList.add('active');
};

document.getElementById('btn-cancel-delete').onclick = () => {
    popupDeleteChat.classList.remove('active');
    document.getElementById('overlay-dark').classList.remove('active');
};

document.getElementById('btn-confirm-delete').onclick = async () => {
    const forEveryone = document.getElementById('delete-for-everyone').checked;
    try {
        await request('/delete-chat', 'POST', { TargetUserId: contextMenuTargetId, ForEveryone: forEveryone });
        
        myChats = myChats.filter(c => (c.targetUserId || c.TargetUserId) !== contextMenuTargetId);
        renderChats();
        
        if (currentChat && (currentChat.targetUserId || currentChat.TargetUserId) === contextMenuTargetId) {
            currentChat = null;
            document.getElementById('message-list').innerHTML = '';
            document.getElementById('current-chat-name').innerText = "Оберіть чат";
            document.getElementById('current-chat-status').innerText = "";
            document.getElementById('current-chat-avatar').style.background = '#2E8BFF';
            document.getElementById('current-chat-avatar').style.backgroundImage = 'none';
            document.getElementById('current-chat-avatar').innerText = '';
        }
        
        popupDeleteChat.classList.remove('active');
        document.getElementById('overlay-dark').classList.remove('active');
    } catch (e) { alert("Помилка видалення: " + e.message); }
};

async function openChat(chat) {
    // === СБРАСЫВАЕМ СЧЕТЧИК ПРИ ОТКРЫТИИ ЧАТА ===
    chat.unreadCount = 0;
    chat.UnreadCount = 0;
    
    currentChat = chat;
    const name = chat.targetUsername || chat.TargetUsername;
    const id = chat.targetUserId || chat.TargetUserId;
    const avatarUrl = chat.targetAvatarUrl || chat.TargetAvatarUrl;
    const isOnline = chat.isOnline !== undefined ? chat.isOnline : chat.IsOnline;
    const lastSeen = chat.lastSeenUtc || chat.LastSeenUtc;

    document.getElementById('current-chat-name').innerText = name;
    updateOnlineStatusUI(isOnline, lastSeen);
    
    const headerAvatar = document.getElementById('current-chat-avatar');
    if (avatarUrl) {
        headerAvatar.style.backgroundImage = `url('${avatarUrl}')`;
        headerAvatar.style.backgroundSize = 'cover';
        headerAvatar.style.backgroundPosition = 'center';
        headerAvatar.innerText = '';
    } else {
        headerAvatar.style.background = chat.colorHex || chat.ColorHex || '#2E8BFF';
        headerAvatar.innerText = name.charAt(0).toUpperCase();
        headerAvatar.style.display = 'flex';
        headerAvatar.style.alignItems = 'center';
        headerAvatar.style.justifyContent = 'center';
        headerAvatar.style.color = 'white';
    }

    const list = document.getElementById('message-list');
    list.innerHTML = ''; renderChats();
    
    if (hubConnection && hubConnection.state === "Connected" && document.hasFocus()) {
        hubConnection.invoke("MarkAsRead", id).catch(console.error);
    }

    if (!chat.historyLoaded) {
        try {
            const history = await request(`/history?target=${id}`);
            chat.messages = (history || []).map(m => ({
                id: m.id || m.Id, text: m.text || m.Text, time: formatTime(m.createdAtUtc || m.CreatedAtUtc), isMine: (m.senderId || m.SenderId) === myId, isRead: m.isRead || m.IsRead || false
            }));
            chat.historyLoaded = true;
        } catch (e) { console.error(e); }
    }
    (chat.messages || []).sort((a, b) => a.id - b.id).forEach(m => renderBubble(m.text, m.time, m.isMine, m.isRead));
    list.scrollTop = list.scrollHeight;
}
// --- ФУНКЦИЯ ДЛЯ ПРИНУДИТЕЛЬНОГО СКАЧИВАНИЯ ФАЙЛОВ ЧЕРЕЗ TAURI ---
// --- ФУНКЦИЯ ДЛЯ ПРИНУДИТЕЛЬНОГО СКАЧИВАНИЯ ФАЙЛОВ ЧЕРЕЗ TAURI V2 ---
window.downloadFile = async (url, fileName) => {
    try {
        // Проверяем, установлены ли плагины
        if (window.__TAURI__ && window.__TAURI__.dialog && window.__TAURI__.fs) {
            const { save } = window.__TAURI__.dialog;
            const { writeFile } = window.__TAURI__.fs;

            // 1. Вызываем нативное окно Windows "Сохранить как..."
            const filePath = await save({ defaultPath: fileName });
            
            // Если юзер нажал "Отмена"
            if (!filePath) return;

            // 2. Скачиваем файл в оперативку
            const res = await fetch(url);
            const buffer = await res.arrayBuffer();
            const uint8Array = new Uint8Array(buffer);

            // 3. Записываем файл (В Tauri v2 метод называется writeFile)
            await writeFile(filePath, uint8Array);

            // 4. Показываем системное уведомление об успехе
            if (window.__TAURI__.notification) {
                window.__TAURI__.notification.sendNotification({
                    title: "Завантаження завершено",
                    body: `Файл успішно збережено: ${fileName}`
                });
            }
        } else {
            // ФОЛБЭК: Если плагины еще не загрузились, скачиваем как в браузере
            const res = await fetch(url);
            const blob = await res.blob();
            const blobUrl = window.URL.createObjectURL(blob);
            const a = document.createElement('a');
            a.style.display = 'none';
            a.href = blobUrl;
            a.download = fileName;
            document.body.appendChild(a);
            a.click();
            window.URL.revokeObjectURL(blobUrl);
            document.body.removeChild(a);
        }
    } catch (e) {
        console.error('Помилка завантаження:', e);
        alert("Помилка збереження файлу: " + e.message);
    }
};

function renderBubble(text, time, isMine, isRead) {
    const container = document.getElementById('message-list');
    const row = document.createElement('div');
    row.className = `msg-row ${isMine ? 'mine' : 'theirs'}`;
    
    let contentHtml = text || "";
    let isMedia = false; 
    
    if (text && text.includes('/uploads/')) {
        isMedia = true;
        const ext = text.split('.').pop().toLowerCase();
        const imgExts = ['jpg', 'jpeg', 'png', 'gif', 'webp'];
        const vidExts = ['mp4', 'webm', 'ogg', 'mov'];
        
        if (imgExts.includes(ext)) {
            // ФОТО: Оборачиваем в контейнер и добавляем кнопку
            contentHtml = `
                <div class="media-message-container">
                    <button class="media-download-btn" onclick="downloadFile('${text}', 'Photo_${ext.toUpperCase()}.${ext}')">
                        <img src="./icons/ustanovit.png" alt="download">
                    </button>
                    <img src="${text}" class="msg-image" alt="photo" onclick="window.open('${text}', '_blank')" />
                </div>`;
        } else if (vidExts.includes(ext)) {
            // ВИДЕО: Оборачиваем в контейнер и добавляем кнопку
            contentHtml = `
                <div class="media-message-container">
                    <button class="media-download-btn" onclick="downloadFile('${text}', 'Video_${ext.toUpperCase()}.${ext}')">
                        <img src="./icons/ustanovit.png" alt="download">
                    </button>
                    <video src="${text}" controls class="msg-video" preload="metadata"></video>
                </div>`;
        } else {
            // ДОКУМЕНТЫ (остается наша крутая карточка из прошлого шага)
            const fileName = `Файл_${ext.toUpperCase()}.${ext}`;
            contentHtml = `
                <div class="file-message-box">
                    <div class="file-icon-area">📁</div>
                    <div class="file-info-area">
                        <div class="file-name">${fileName}</div>
                        <div class="file-actions">
                            <button class="btn-file-run" onclick="window.open('${text}', '_blank')">Запустити</button>
                            <button class="btn-file-download" onclick="downloadFile('${text}', '${fileName}')">Зберегти</button>
                              
                          
                        </div>
                    </div>
                </div>`;
        }
    }
    
    let ticks = "";
    if (isMine) {
        const iconName = isRead ? 'odnagalochka.png' : 'dvegalochki.png';
        ticks = `<img src="./icons/${iconName}" class="msg-tick-icon" alt="status">`;
    }

    const bubbleClass = isMedia ? "msg-bubble media-bubble" : "msg-bubble";

    row.innerHTML = `<div class="${bubbleClass}">${contentHtml}</div><div class="msg-time-container"><span class="msg-time">${time}</span>${ticks}</div>`;
    container.appendChild(row); 
    container.scrollTop = container.scrollHeight;
}

const popupProfile = document.getElementById('popup-user-profile');

document.getElementById('chat-profile-click-area').onclick = async () => {
    if (!currentChat) return;
    const id = currentChat.targetUserId || currentChat.TargetUserId;
    const name = currentChat.targetUsername || currentChat.TargetUsername;
    const phone = currentChat.targetPhone || currentChat.TargetPhone || "Приховано";
    const avatarUrl = currentChat.targetAvatarUrl || currentChat.TargetAvatarUrl;
    const isOnline = currentChat.isOnline !== undefined ? currentChat.isOnline : currentChat.IsOnline;
    const lastSeen = currentChat.lastSeenUtc || currentChat.LastSeenUtc;

    document.getElementById('profile-card-name').innerText = name;
    document.getElementById('profile-card-phone').innerText = phone;
    document.getElementById('profile-card-username').innerText = "@" + name.toLowerCase().replace(" ", "_");
    
    updateOnlineStatusUI(isOnline, lastSeen);

    const profileAvatar = document.getElementById('profile-card-avatar');
    if (avatarUrl) {
        profileAvatar.style.backgroundImage = `url('${avatarUrl}')`;
        profileAvatar.style.backgroundSize = 'cover';
        profileAvatar.style.backgroundPosition = 'center';
        profileAvatar.innerText = '';
    } else {
        profileAvatar.style.background = currentChat.colorHex || currentChat.ColorHex || '#2E8BFF';
        profileAvatar.innerText = name.charAt(0).toUpperCase();
        profileAvatar.style.display = 'flex';
        profileAvatar.style.alignItems = 'center';
        profileAvatar.style.justifyContent = 'center';
        profileAvatar.style.color = 'white';
        profileAvatar.style.fontSize = '32px';
    }

    try {
        const state = await request(`/check-block?targetId=${id}`);
        isCurrentTargetBlocked = state.didIBlock || state.DidIBlock || false;
    } catch { isCurrentTargetBlocked = false; }
    
    document.getElementById('btn-block-user').innerText = isCurrentTargetBlocked ? "Розблокувати" : "Заблокувати";
    document.getElementById('overlay-dark').classList.add('active');
    popupProfile.classList.add('active');
};

document.getElementById('btn-block-user').onclick = async () => {
    if (!currentChat) return;
    const id = currentChat.targetUserId || currentChat.TargetUserId;
    const endpoint = isCurrentTargetBlocked ? "/unblock" : "/block";
    try {
        await request(endpoint, 'POST', { TargetUserId: id });
        isCurrentTargetBlocked = !isCurrentTargetBlocked;
        document.getElementById('btn-block-user').innerText = isCurrentTargetBlocked ? "Розблокувати" : "Заблокувати";
    } catch (e) { alert(e.message); }
};

document.getElementById('btn-close-profile').onclick = () => {
    document.getElementById('overlay-dark').classList.remove('active');
    popupProfile.classList.remove('active');
};

document.getElementById('btn-login').onclick = async () => {
    const p = normalizePhone(document.getElementById('login-phone').value);
    const pass = document.getElementById('login-pass').value;
    try {
        const res = await request('/login', 'POST', { PhoneNumber: p, Password: pass });
        await initSession(res.Id || res.id, res.Username || res.username, res.Phone || res.phone, res.Token || res.token, res.AvatarUrl || res.avatarUrl);
    } catch (e) { showError('error-login', e.message); }
};

document.getElementById('btn-reg-next').onclick = async () => {
    regPhone = normalizePhone(document.getElementById('reg-phone').value);
    regPass = document.getElementById('reg-pass').value;

    if (!regPhone) {
        showError('error-reg', "Введіть коректний номер телефону.");
        return;
    }
    if (regPass.length < 8) {
        showError('error-reg', "Пароль має бути не менше 8 символів.");
        return;
    }

    try {
        const res = await request(`/check-phone/${encodeURIComponent(regPhone)}`);
        if (res && (res.exists || res.Exists)) {
            showError('error-reg', "Акаунт з таким номером вже існує! Увійдіть в систему.");
            return;
        }
    } catch (e) {
        showError('error-reg', "Помилка перевірки номеру: " + e.message);
        return;
    }

    hideErrors();
    switchPanel('confirmPass');
};

document.getElementById('btn-confirm-next').onclick = async () => {
    if (document.getElementById('confirm-pass').value === regPass) {
        try { await request('/register', 'POST', { PhoneNumber: regPhone }); switchPanel('verify'); } catch (e) { showError('error-confirm', e.message); }
    } else showError('error-confirm', "Паролі не співпадають");
};

document.getElementById('btn-verify-next').onclick = async () => {
    const codeInput = document.getElementById('sms-code').value.trim();
    if (!codeInput) {
        showError('error-verify', "Введіть код з SMS.");
        return;
    }
    try {
        const res = await request('/verify', 'POST', { PhoneNumber: regPhone, Code: codeInput, Password: regPass });
        token = res.Token || res.token; 
        myId = res.Id || res.id; 
        switchPanel('setUsername');
    } catch (e) { showError('error-verify', e.message); }
};

document.getElementById('btn-save-username').onclick = async () => {
    const nick = document.getElementById('reg-username').value.replace('@', '');
    try { await request('/change-username', 'POST', { NewUsername: nick }); await initSession(myId, nick, regPhone, token, null); } catch (e) { showError('error-username', e.message); }
};

document.getElementById('btn-send').onclick = async () => {
    const i = document.getElementById('input-message'); const t = i.value.trim();
    if (t && currentChat && hubConnection) {
        i.value = ''; try { await hubConnection.invoke("SendMessage", currentChat.targetUserId || currentChat.TargetUserId, t); } catch (e) { console.error(e); }
    }
};

document.getElementById('input-message').onkeydown = e => { if (e.key === 'Enter') document.getElementById('btn-send').click(); };

document.getElementById('input-global-search').oninput = async e => {
    const q = e.target.value.trim().replace('@', ''); if (!q) return renderChats();
    try {
        const res = await request(`/search/${encodeURIComponent(q)}`);
        const rid = res.Id || res.id; if (rid === myId) return renderChats();
        renderChats([{ 
            TargetUserId: rid, 
            TargetUsername: res.Username || res.username, 
            TargetPhone: res.Phone || res.phone, 
            TargetAvatarUrl: res.AvatarUrl || res.avatarUrl,
            IsOnline: res.IsOnline || res.isOnline,
            LastSeenUtc: res.LastSeenUtc || res.lastSeenUtc,
            LastMessage: "Знайдений користувач" 
        }]);
    } catch { 
        renderChats(myChats.filter(c => (c.targetUsername || c.TargetUsername).toLowerCase().includes(q.toLowerCase()))); 
    }
};

const popupUser = document.getElementById('popup-change-username');
document.getElementById('btn-edit-username').onclick = () => {
    document.getElementById('input-new-username').value = document.getElementById('drawer-username').innerText.replace('@', '');
    popupUser.classList.add('active');
};
document.getElementById('btn-cancel-username').onclick = () => { popupUser.classList.remove('active'); };
document.getElementById('btn-save-new-username').onclick = async () => {
    const n = document.getElementById('input-new-username').value.trim();
    try { await request('/change-username', 'POST', { NewUsername: n }); document.getElementById('drawer-username').innerText = "@" + n; popupUser.classList.remove('active'); } catch (e) { showError('error-change-username', e.message); }
};

const popupPrivacy = document.getElementById('popup-privacy');
document.getElementById('btn-privacy-settings').onclick = () => { popupPrivacy.classList.add('active'); };
document.getElementById('btn-close-privacy').onclick = () => { popupPrivacy.classList.remove('active'); };

document.getElementById('toggle-hide-phone').onchange = async (e) => {
    const isHidden = e.target.checked;
    try {
        await request('/update-privacy', 'POST', { HidePhoneNumber: isHidden });
    } catch (err) {
        alert("Помилка: " + err.message);
        e.target.checked = !isHidden; 
    }
};

document.getElementById('btn-menu').onclick = () => { document.getElementById('overlay-dark').classList.add('active'); document.getElementById('settings-drawer').classList.add('active'); };
document.getElementById('overlay-dark').onclick = () => {
    document.getElementById('overlay-dark').classList.remove('active'); 
    document.getElementById('settings-drawer').classList.remove('active');
    popupUser.classList.remove('active'); 
    popupProfile.classList.remove('active'); 
    popupPrivacy.classList.remove('active');
    popupDeleteChat.classList.remove('active'); 
};
document.getElementById('btn-logout').onclick = async () => { if (hubConnection) await hubConnection.stop(); localStorage.clear(); location.reload(); };

document.getElementById('btn-go-to-register').onclick = () => switchPanel('register');
document.getElementById('btn-go-to-login').onclick = () => switchPanel('login');
document.getElementById('btn-back-to-reg').onclick = () => switchPanel('register');
document.getElementById('btn-back-to-reg-2').onclick = () => switchPanel('register');

const avatarInput = document.getElementById('avatar-upload-input');
const btnChangeAvatar = document.getElementById('btn-change-avatar');
btnChangeAvatar.onclick = () => avatarInput.click();

avatarInput.onchange = async (e) => {
    const file = e.target.files[0];
    if (!file) return;
    const formData = new FormData();
    formData.append("file", file);
    try {
        const res = await fetch(`${SERVER_URL}/upload-avatar`, { method: 'POST', headers: { 'Authorization': `Bearer ${token}` }, body: formData });
        if (!res.ok) throw new Error("Помилка");
        const data = await res.json();
        const newAvatarUrl = data.url;
        const myAvatar = document.getElementById('my-avatar-large');
        myAvatar.style.backgroundImage = `url('${newAvatarUrl}')`;
        myAvatar.style.backgroundSize = 'cover';
        myAvatar.style.backgroundPosition = 'center';
    } catch (err) { alert("Помилка: " + err.message); }
};

initAttachmentMenu(
    async (fileUrl) => {
        if (currentChat && hubConnection) {
            try { await hubConnection.invoke("SendMessage", currentChat.targetUserId || currentChat.TargetUserId, fileUrl); } catch (e) { console.error(e); }
        }
    },
    () => token, 
    () => SERVER_URL
);

document.addEventListener('DOMContentLoaded', async () => {
    const savedToken = localStorage.getItem('token');
    if (savedToken) {
        token = savedToken;
        try {
            const me = await request('/me');
            await initSession(me.Id || me.id, me.Username || me.username, me.Phone || me.phone, token, me.AvatarUrl || me.avatarUrl, me.HidePhoneNumber || me.hidePhoneNumber);
        } catch (e) {
            localStorage.removeItem('token');
            switchPanel('login');
        }
    } else { switchPanel('login'); }
});

window.addEventListener('blur', () => {
    if (hubConnection && hubConnection.state === "Connected") {
        hubConnection.invoke("UpdatePresence", false).catch(console.error);
    }
});

window.addEventListener('focus', () => {
    // Если висит уведомление на экране - сразу убиваем его, мы же зашли в чат!
    if (activeNotification) {
        activeNotification.close();
        activeNotification = null;
    }

    if (hubConnection && hubConnection.state === "Connected") {
        hubConnection.invoke("UpdatePresence", true).catch(console.error);
        if (currentChat) {
            hubConnection.invoke("MarkAsRead", currentChat.targetUserId || currentChat.TargetUserId).catch(console.error);
            
            // Сбрасываем счетчик непрочитанных при фокусе
            currentChat.unreadCount = 0;
            currentChat.UnreadCount = 0;
            renderChats();
        }
    }
});