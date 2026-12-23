"use strict";

const FIRST_WAIT = 1000;
const LONGEST_WAIT = 10000;
const FADE = 400;

const key = location.hash.slice(1);
const stage = document.getElementById("stage");
let current = null;
let timer = 0;
let wait = FIRST_WAIT;
let greeted = false;

const pause = ms => new Promise(done => setTimeout(done, ms));

async function listen() {
  for (;;) {
    try {
      const reply = await fetch("/overlay/events", { headers: { Authorization: "Bearer " + key }, cache: "no-store" });
      if (reply.ok) await readLines(reply.body);
    } catch {
      // The bot is closed or restarting. Try again below.
    }
    await pause(wait);
    wait = Math.min(wait * 1.5, LONGEST_WAIT);
  }
}

async function readLines(body) {
  const reader = body.getReader();
  const decoder = new TextDecoder();
  let text = "";
  for (;;) {
    const { done, value } = await reader.read();
    if (done) return;
    text += decoder.decode(value, { stream: true });
    const lines = text.split("\n");
    text = lines.pop();
    for (const line of lines) if (line) receive(JSON.parse(line));
  }
}

function receive({ name, data }) {
  if (name === "hello") {
    // A new connection can mean the bot was updated, and this page with it.
    if (greeted) location.reload();
    greeted = true;
    wait = FIRST_WAIT;
  } else if (name === "alert") show(data);
}

async function show(alert) {
  clear();
  const card = document.createElement("div");
  card.className = "card";
  if (alert.width) {
    card.classList.add("sized");
    card.style.width = alert.width + "px";
    card.style.height = alert.height + "px";
  }
  current = card;
  stage.dataset.position = alert.position;
  stage.append(card);

  await Promise.all(alert.layers.map(layer => {
    const { element, ready } = layer.type === "image" ? picture(layer) : text(layer);
    if (layer.box) place(element, layer.box);
    card.append(element);
    return ready;
  }));
  if (current !== card) return;

  // Reading the size draws the card once in its starting place, so the fade has something to start from.
  card.getBoundingClientRect();
  card.classList.add("shown");
  timer = setTimeout(() => {
    card.classList.remove("shown");
    timer = setTimeout(clear, FADE);
  }, alert.seconds * 1000);
}

function place(element, box) {
  element.style.left = box.x + "%";
  element.style.top = box.y + "%";
  element.style.width = box.width + "%";
  element.style.height = box.height + "%";
}

function text(layer) {
  const element = document.createElement("div");
  element.className = "text";
  element.textContent = layer.text;
  element.style.fontSize = layer.size + "px";
  element.style.color = layer.color;
  if (layer.font) {
    element.style.fontFamily = JSON.stringify(layer.font) + ", Laggieo, sans-serif";
    element.style.fontWeight = 700;
    return { element };
  }
  // The first alert waits for the font, so the text doesn't change shape on stream.
  return { element, ready: document.fonts.load("20px Laggieo").catch(() => {}) };
}

function picture(layer) {
  const element = document.createElement(layer.video ? "video" : "img");
  element.className = "picture";
  const ready = new Promise(done => {
    element.addEventListener(layer.video ? "loadeddata" : "load", done, { once: true });
    element.addEventListener("error", () => { element.remove(); done(); }, { once: true });
  });
  if (layer.video) {
    element.muted = true;
    element.loop = true;
    element.autoplay = true;
    element.src = layer.src;
  } else {
    // A fresh address makes a GIF start from its first frame.
    element.src = layer.src + "?" + Date.now();
  }
  return { element, ready };
}

function clear() {
  clearTimeout(timer);
  for (const video of stage.querySelectorAll("video")) {
    video.removeAttribute("src");
    video.load();
  }
  stage.replaceChildren();
  current = null;
}

listen();
